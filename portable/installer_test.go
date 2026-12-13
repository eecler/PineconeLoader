package main

import (
	"debug/pe"
	"encoding/binary"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"testing/fstest"
)

func writeTest(t *testing.T, name, text string) {
	t.Helper()
	if err := os.MkdirAll(filepath.Dir(name), 0700); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(name, []byte(text), 0600); err != nil {
		t.Fatal(err)
	}
}
func readTest(t *testing.T, name string) string {
	t.Helper()
	data, err := os.ReadFile(name)
	if err != nil {
		t.Fatal(err)
	}
	return string(data)
}

type fixture struct {
	root, game, config string
	payload            fstest.MapFS
}

func newFixture(t *testing.T, app string, machine uint16) fixture {
	t.Helper()
	root := t.TempDir()
	lib := filepath.Join(root, "Custom library", "Игры")
	game := filepath.Join(lib, "steamapps", "common", gameName)
	writeTest(t, filepath.Join(root, "steamapps/libraryfolders.vdf"), `"libraryfolders" { "1" { "path" `+strconv.Quote(lib)+` } }`)
	writeTest(t, filepath.Join(root, "config/loginusers.vdf"), `"users" { "76561197960265729" { "Timestamp" "2" } "76561197960265730" { "Timestamp" "5" }}`)
	config := filepath.Join(root, "userdata/2/config/localconfig.vdf")
	writeTest(t, config, "// Steam\r\n"+`"UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "Apps" { "123" { "LaunchOptions" "Other game" } `+app+` } } } } }`)
	// Minimal PE header used only to exercise architecture selection.
	header := make([]byte, 128)
	copy(header, []byte("MZ"))
	binary.LittleEndian.PutUint32(header[60:], 64)
	copy(header[64:], []byte("PE\x00\x00"))
	binary.LittleEndian.PutUint16(header[68:], machine)
	writeTest(t, filepath.Join(game, gameName+".exe"), string(header))
	writeTest(t, filepath.Join(game, gameName+"_Data/Managed/Assembly-CSharp.dll"), "original")
	payload := fstest.MapFS{}
	for _, file := range loaderFiles[1:] {
		name := strings.TrimPrefix(file, "PineconeLoader/")
		payload[name] = &fstest.MapFile{Data: []byte(name)}
	}
	for _, arch := range []string{"x64", "x86"} {
		payload[arch+"/winhttp.dll"] = &fstest.MapFile{Data: []byte(arch)}
	}
	return fixture{root, game, config, payload}
}
func (f fixture) change(remove, proton bool) error {
	return changeInstall(f.game, f.payload, remove, proton, []string{f.root}, func() error { return nil })
}

func TestSteamRoundTrip(t *testing.T) {
	for _, app := range []string{"", `"1342330" { "LastPlayed" "22" }`, `"1342330" { "LaunchOptions" "" }`, `"1342330" { "LaunchOptions" "-flag \"с пробелами\"" }`} {
		t.Run(app, func(t *testing.T) {
			f := newFixture(t, app, pe.IMAGE_FILE_MACHINE_AMD64)
			before := readTest(t, f.config)
			if err := f.change(false, true); err != nil {
				t.Fatal(err)
			}
			if !installed(f.game) || readTest(t, filepath.Join(f.game, "winhttp.dll")) != "x64" {
				t.Fatal("Missing x64 installation")
			}
			mod := filepath.Join(f.game, "PineconeLoader/Mods/My Mod/manifest.json")
			settings := filepath.Join(f.game, "PineconeLoader/config.json")
			writeTest(t, mod, "mod")
			writeTest(t, settings, "settings")
			f.payload["x64/winhttp.dll"].Data = []byte("update")
			if err := f.change(false, true); err != nil {
				t.Fatal(err)
			}
			if strings.Count(readTest(t, f.config), protonPrefix) != 1 || readTest(t, filepath.Join(f.game, "winhttp.dll")) != "update" {
				t.Fatal("Reinstall failed")
			}
			if err := f.change(true, true); err != nil {
				t.Fatal(err)
			}
			if readTest(t, f.config) != before || installed(f.game) || readTest(t, mod) != "mod" || readTest(t, settings) != "settings" {
				t.Fatal("Uninstall altered Steam or user data")
			}
			if readTest(t, filepath.Join(f.game, gameName+"_Data/Managed/Assembly-CSharp.dll")) != "original" {
				t.Fatal("Original modified")
			}
			for _, file := range loaderFiles {
				if _, err := os.Lstat(filepath.Join(f.game, file)); !os.IsNotExist(err) {
					t.Fatal("Left behind", file)
				}
			}
		})
	}
}
func TestWindowsNoSteamEdits(t *testing.T) {
	f := newFixture(t, `"1342330" { "LaunchOptions" "wrapper %command%" }`, pe.IMAGE_FILE_MACHINE_I386)
	before := readTest(t, f.config)
	if err := f.change(false, false); err != nil {
		t.Fatal(err)
	}
	if readTest(t, filepath.Join(f.game, "winhttp.dll")) != "x86" {
		t.Fatal("Expected x86")
	}
	if err := f.change(true, false); err != nil {
		t.Fatal(err)
	}
	if f.change(false, true) == nil || readTest(t, f.config) != before {
		t.Fatal("Unexpected Steam edit")
	}
}
func TestForeignFiles(t *testing.T) {
	f := newFixture(t, "", pe.IMAGE_FILE_MACHINE_AMD64)
	path := filepath.Join(f.game, "winhttp.dll")
	writeTest(t, path, "foreign")
	if f.change(false, true) == nil || readTest(t, path) != "foreign" {
		t.Fatal("Overwrote foreign loader")
	}
	if err := os.Remove(path); err != nil {
		t.Fatal(err)
	}
	if err := f.change(false, true); err != nil {
		t.Fatal(err)
	}
	writeTest(t, path, "foreign")
	if f.change(true, true) == nil || readTest(t, path) != "foreign" {
		t.Fatal("Removed modified file")
	}
}
func TestSteamRollback(t *testing.T) {
	f := newFixture(t, "", pe.IMAGE_FILE_MACHINE_AMD64)
	if err := f.change(false, true); err != nil {
		t.Fatal(err)
	}
	n := 0
	race := func() error {
		n++
		if n == 3 {
			writeTest(t, f.config, "new options")
		}
		return nil
	}
	err := changeInstall(f.game, nil, true, true, []string{f.root}, race)
	if err == nil || !installed(f.game) || readTest(t, f.config) != "new options" {
		t.Fatal("Rollback failed", err)
	}
	for _, name := range loaderFiles {
		if _, err := os.Stat(filepath.Join(f.game, name)); err != nil {
			t.Fatal(err)
		}
	}
}
func TestIncompletePayload(t *testing.T) {
	f := newFixture(t, "", pe.IMAGE_FILE_MACHINE_AMD64)
	delete(f.payload, "core/Mgt2.Loader.dll")
	if f.change(false, true) == nil || installed(f.game) {
		t.Fatal("Installed incomplete payload")
	}
}

func TestFileChangedDuringUpdate(t *testing.T) {
	f := newFixture(t, "", pe.IMAGE_FILE_MACHINE_AMD64)
	if err := f.change(false, true); err != nil {
		t.Fatal(err)
	}
	path := filepath.Join(f.game, "doorstop_config.ini")
	n := 0
	err := changeInstall(f.game, f.payload, false, true, []string{f.root}, func() error {
		n++
		if n == 2 {
			writeTest(t, path, "new user config")
		}
		return nil
	})
	if err == nil || readTest(t, path) != "new user config" || !installed(f.game) {
		t.Fatal("Removed concurrent changes")
	}
}

func TestSymlinkedDirectory(t *testing.T) {
	f := newFixture(t, "", pe.IMAGE_FILE_MACHINE_AMD64)
	other := t.TempDir()
	if err := os.Symlink(other, filepath.Join(f.game, loaderFolder)); err != nil {
		t.Skip(err)
	}
	if f.change(false, true) == nil {
		t.Fatal("Followed symbolic link")
	}
	entries, err := os.ReadDir(other)
	if err != nil || len(entries) > 0 {
		t.Fatal("Wrote outside game folder")
	}
}
