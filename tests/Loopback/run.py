"""macOS integration test. Build scripts/package.sh and scripts/sdk.sh first."""
import os
from pathlib import Path
import shutil
import signal
import subprocess
import tempfile
import time
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
DIST = HERE.parents[1] / "dist"
GAME = Path(os.environ.get("MGT2_APP", Path.home() /
            "Library/Application Support/Steam/steamapps/common/Mad Games Tycoon 2/Mad Games Tycoon 2.app"))


def launch(folder, role, mismatch):
    work = folder / role
    pack = work / "pack"
    shutil.copytree(DIST / "PineconeLoader", pack)
    with ZipFile(DIST / "PineconeLoader-Samples.zip") as samples:
        samples.extractall(pack)
    probe = pack / "Mods/Probe"
    probe.mkdir()
    shutil.copy(HERE / "bin/Release/netstandard2.1/Probe.dll", probe)
    manifest = (HERE / "manifest.json").read_bytes()
    if role == "client" and mismatch:
        manifest += b" "
    (probe / "manifest.json").write_bytes(manifest)
    profile = work / "profile"
    profile.mkdir()
    env = dict(os.environ, MGT2_TEST_PROFILE=str(profile), MP_TEST=str(folder),
               ROLE=role, SteamAppId="1342330", SteamGameId="1342330")
    return subprocess.Popen([pack / "launch.sh", GAME, "-batchmode", "-nographics",
                             "-logFile", work / "player.log"], env=env, start_new_session=True,
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def run(mismatch):
    folder = Path(tempfile.mkdtemp(prefix="loopback-", dir=DIST))
    print("Test profiles and logs in", folder, flush=True)
    processes = []
    try:
        for role in ("host", "client"):
            processes.append(launch(folder, role, mismatch))
            time.sleep(2)
        for _ in range(100):
            if any(p.poll() is not None for p in processes):
                raise RuntimeError("MGT2 stopped before the test completed")
            if (folder / "reject").exists() or (folder / "client.done").exists():
                break
            time.sleep(1)
        else:
            raise TimeoutError("Check both player.log and pack/loader.log files")
        host = (folder / "host/pack/loader.log").read_text()
        client = (folder / "client/pack/loader.log").read_text()
        if mismatch:
            if "Rejected incompatible" not in host or (folder / "client.lobby").exists():
                raise RuntimeError("Incompatible client was not rejected before player assignment")
            print("Profile mismatch passed")
            return
        for role, log, player in (("host", host, 100000), ("client", client, 100001)):
            if (not (folder / (role + ".done")).exists() or f"player {player} " not in log
                    or "loadedFromSave=True, trackedWeeks=1" not in log
                    or "data=42 loaded=True" not in log or log.count("[test.probe] Catalogs ") != 2):
                raise RuntimeError(f"Unexpected {role} result")
        if client.count("remote data 42") != 1:
            raise RuntimeError("Missing or repeated client update")
        print("Multiplayer save and reload passed")
    finally:
        for p in processes:
            if p.poll() is None:
                os.killpg(p.pid, signal.SIGTERM)
        for p in processes:
            p.wait(timeout=10)


if __name__ == "__main__":
    subprocess.run(["dotnet", "build", HERE, "-c", "Release", "-p:UseSharedCompilation=false",
                    f"-p:GameManaged={GAME}/Contents/Resources/Data/Managed"], check=True)
    run(True)
    run(False)
