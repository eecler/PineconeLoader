"use strict";
const el=id=>document.getElementById(id);
const ru=navigator.language.toLowerCase().startsWith("ru");
const t=(en,rus)=>ru?rus:en;
document.documentElement.lang=ru?"ru":"en";
const token=location.hash.slice(1)||sessionStorage.pinecone;
sessionStorage.pinecone=token;
history.replaceState(null,"","/");
async function call(Action,Game="") {
  const response=await fetch("/api",{method:"POST",headers:{"X-Pinecone":token,"Content-Type":"application/json"},body:JSON.stringify({Action,Game})});
  if (!response.ok) throw Error(t("Reopen PineconeLoader.","Откройте PineconeLoader заново."));
  const data=await response.json();
  if (data.Error) throw Error(data.Error);
  return data;
}
const game=el("game");
el("folderLabel").textContent=t("Steam game folder","Папка игры в Steam");
el("updatesTitle").textContent=t("Updates from GitHub","Обновления с GitHub");
el("folder").textContent=t("Open Mods","Папка модов");
el("uninstall").textContent=t("Uninstall","Удалить");
el("hint").textContent=t("Quit the game and Steam before making changes. Open Mods in the main menu after launching the game.","Перед изменениями закройте игру и Steam. После запуска игры откройте раздел «Моды» в главном меню.");
function show(active) {
  el("badge").classList.toggle("active",active);
  el("badge").textContent=active?t("Installed","Установлен"):t("Not installed","Не установлен");
  el("install").textContent=active?t("Reinstall","Переустановить"):t("Install","Установить");
  el("folder").hidden=el("uninstall").hidden=!active;
  el("install").disabled=!game.value;
}
async function perform(action) {
  if(action==="uninstall"&&!confirm(t("Remove PineconeLoader? Mods and settings will be kept.","Удалить PineconeLoader? Моды и настройки сохранятся.")))return;
  const msg=el("result");
  msg.className="";
  msg.textContent="";
  for(const x of document.querySelectorAll("section button,input"))x.disabled=true;
  try{
    const r=await call(action,game.value);
    if(action==="init"){
      el("gameTitle").textContent=r.Platform==="linux"?"Linux · Steam Proton":"Windows · Steam";
      for(const path of r.Games||[])el("paths").append(new Option(path,path));
      if(r.Games?.length===1)game.value=r.Games[0];
      else game.placeholder=t("Select or enter the game folder","Выберите или укажите папку игры");
    }
    if(action==="install")msg.textContent=t("Installed. Open Steam and press Play.","Готово. Откройте Steam и нажмите «Играть».");
    if(action==="uninstall")msg.textContent=t("Removed. Your mods and settings are preserved.","Загрузчик удалён. Моды и настройки сохранены.");
    show(r.Installed);
  }catch(e){msg.className="error";msg.textContent=e.message}
  finally{for(const x of document.querySelectorAll("section button,input"))x.disabled=false;el("install").disabled=!game.value}
}
let available=false;
async function update() {
  const button=el("update"),status=el("status");
  button.disabled=true;
  button.textContent=available?t("Downloading…","Загрузка…"):t("Checking…","Проверка…");
  try{
    const r=await call(available?"download":"check");
    if(available){status.textContent=t("Verified. Unpack and run ","Проверено. Распакуйте и запустите ")+r.Result;available=false}
    else{available=!!r.Result;status.textContent=available?t("New version ","Доступна версия ")+r.Result:t("You’re up to date.","Установщик последней версии.")}
  } catch(e){status.textContent=e.message}
  finally{button.disabled=false;button.textContent=available?t("Download","Скачать"):t("Check","Проверить")}
}
for(const action of ["install","folder","uninstall"])el(action).onclick=()=>perform(action);
game.onchange=()=>perform("refresh");
el("update").onclick=update;
show(false);
perform("init");
update();
setInterval(()=>call("ping").catch(()=>{}),30000);
