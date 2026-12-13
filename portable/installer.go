package main

import (
	"crypto/sha256"
	"debug/pe"
	"encoding/json"
	"errors"
	"fmt"
	"io/fs"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"runtime"
	"strconv"
	"strings"
)

const gameName = "Mad Games Tycoon 2"
const loaderFolder = "PineconeLoader"
const receiptPath = loaderFolder + "/.installer.json"
const protonPrefix = "WINEDLLOVERRIDES=winhttp=n,b %command%"

var loaderFolders = []string{loaderFolder, loaderFolder + "/core", loaderFolder + "/licenses", loaderFolder + "/Mods"}

// Only these files are owned by the installer. In particular, the list never
// comes from a receipt or a directory walk of a player's installation.
var loaderFiles = []string{
	"winhttp.dll", "doorstop_config.ini",
	"PineconeLoader/core/Mgt2.Loader.dll", "PineconeLoader/core/Mgt2.Api.dll", "PineconeLoader/core/0Harmony.dll",
	"PineconeLoader/licenses/Harmony.txt", "PineconeLoader/licenses/UnityDoorstop.txt",
}

type installReceipt struct {
	Hashes   map[string]string
	Account  string
	Previous *string
	AddedApp bool
}

func architecture(game string) (string, error) {
	if !filepath.IsAbs(game) {
		return "", errors.New("Select the full path to the Mad Games Tycoon 2 folder")
	}
	for _, name := range []string{gameName + ".exe", gameName + "_Data/Managed/Assembly-CSharp.dll"} {
		info, err := os.Lstat(filepath.Join(game, name))
		if err != nil || !info.Mode().IsRegular() {
			return "", fmt.Errorf("Missing %s. Select the Steam game folder", name)
		}
	}
	exe, err := pe.Open(filepath.Join(game, gameName+".exe"))
	if err != nil {
		return "", err
	}
	defer exe.Close()
	switch exe.Machine {
	case pe.IMAGE_FILE_MACHINE_AMD64:
		return "x64", nil
	case pe.IMAGE_FILE_MACHINE_I386:
		return "x86", nil
	}
	return "", errors.New("Unsupported game architecture")
}

func steamRoots() []string {
	if runtime.GOOS == "windows" {
		var list []string
		reg := filepath.Join(os.Getenv("SystemRoot"), "System32", "reg.exe")
		if out, err := exec.Command(reg, "query", `HKCU\Software\Valve\Steam`, "/v", "SteamPath").Output(); err == nil {
			if _, path, ok := strings.Cut(string(out), "REG_SZ"); ok {
				list = append(list, filepath.FromSlash(strings.TrimSpace(path)))
			}
		}
		for _, key := range []string{"ProgramFiles(x86)", "ProgramFiles"} {
			if p := os.Getenv(key); p != "" {
				list = append(list, filepath.Join(p, "Steam"))
			}
		}
		return list
	}
	h, err := os.UserHomeDir()
	if err != nil {
		return nil
	}
	return []string{filepath.Join(h, ".steam/steam"), filepath.Join(h, ".local/share/Steam"), filepath.Join(h, ".var/app/com.valvesoftware.Steam/.local/share/Steam")}
}

// Keep the owning Steam root separate from a library on another drive.
func steamGames(roots []string) map[string]string {
	games := map[string]string{}
	for _, candidate := range roots {
		root, err := filepath.EvalSymlinks(candidate)
		if err != nil {
			continue
		}
		libs := []string{root}
		if data, err := os.ReadFile(filepath.Join(root, "steamapps", "libraryfolders.vdf")); err == nil {
			if tree, err := parseVDF(string(data)); err == nil {
				if list := tree.find("libraryfolders"); list != nil {
					for key, entry := range list.children {
						if _, err := strconv.ParseUint(key, 10, 32); err != nil {
							continue
						}
						path := entry.value
						if n := entry.find("path"); n != nil {
							path = n.value
						}
						if filepath.IsAbs(path) {
							libs = append(libs, path)
						}
					}
				}
			}
		}
		for _, lib := range libs {
			game, err := filepath.EvalSymlinks(filepath.Join(lib, "steamapps", "common", gameName))
			if err != nil {
				continue
			}
			if _, err = architecture(game); err == nil {
				if prior, ok := games[game]; ok && prior != root {
					games[game] = ""
				} else {
					games[game] = root
				}
			}
		}
	}
	return games
}

func discover() []string {
	var paths []string
	for game := range steamGames(steamRoots()) {
		paths = append(paths, game)
	}
	return paths
}

func installed(game string) bool {
	fi, err := os.Lstat(filepath.Join(game, receiptPath))
	return err == nil && fi.Mode().IsRegular()
}

func checkIdle() error {
	if runtime.GOOS == "windows" {
		out, err := exec.Command(filepath.Join(os.Getenv("SystemRoot"), "System32", "tasklist.exe"), "/FI", "IMAGENAME eq "+gameName+".exe", "/FO", "CSV", "/NH").Output()
		if err != nil {
			return err
		}
		if strings.Contains(strings.ToLower(string(out)), strings.ToLower(gameName+".exe")) {
			return errors.New("Quit Mad Games Tycoon 2 first")
		}
	} else if runtime.GOOS == "linux" {
		procs, err := os.ReadDir("/proc")
		if err != nil {
			return err
		}
		for _, p := range procs {
			if _, err := strconv.Atoi(p.Name()); err != nil {
				continue
			}
			data, _ := os.ReadFile(filepath.Join("/proc", p.Name(), "comm"))
			name := strings.TrimSpace(string(data))
			if name == "steam" || name == "steamwebhelper" || strings.HasPrefix(name, "Mad Games Tyco") {
				return errors.New("Quit Mad Games Tycoon 2 and Steam before changing Proton launch options")
			}
		}
	}
	return nil
}

func install(game string, payload fs.FS) error {
	return changeInstall(game, payload, false, runtime.GOOS == "linux", steamRoots(), checkIdle)
}
func uninstall(game string) error {
	return changeInstall(game, nil, true, runtime.GOOS == "linux", steamRoots(), checkIdle)
}

func fileDigest(data []byte) string { return fmt.Sprintf("%x", sha256.Sum256(data)) }

func changeInstall(game string, payload fs.FS, remove, proton bool, roots []string, idle func() error) error {
	if err := idle(); err != nil {
		return err
	}
	arch, err := architecture(game)
	if err != nil {
		return err
	}
	game, err = filepath.EvalSymlinks(game)
	if err != nil {
		return err
	}
	lock := filepath.Join(game, ".pinecone-install.lock")
	if err := os.Mkdir(lock, 0700); err != nil {
		return fmt.Errorf("Cannot lock game folder: %w", err)
	}
	defer os.Remove(lock)
	if proton {
		// Wine resolves Windows DLL names case-insensitively even on ext4.
		entries, err := os.ReadDir(game)
		if err != nil {
			return err
		}
		for _, entry := range entries {
			for _, expected := range []string{"winhttp.dll", "doorstop_config.ini", loaderFolder} {
				if entry.Name() != expected && strings.EqualFold(entry.Name(), expected) {
					return fmt.Errorf("Conflicting file or directory: %s", entry.Name())
				}
			}
		}
	}
	for _, dir := range loaderFolders {
		path := filepath.Join(game, dir)
		info, err := os.Lstat(path)
		if errors.Is(err, fs.ErrNotExist) {
			continue
		}
		if err != nil || !info.IsDir() {
			return fmt.Errorf("Unsafe folder: %s", path)
		}
	}
	record := installReceipt{Hashes: map[string]string{}}
	existing := installed(game)
	if existing {
		raw, err := os.ReadFile(filepath.Join(game, receiptPath))
		if err != nil {
			return err
		}
		if json.Unmarshal(raw, &record) != nil || len(record.Hashes) != len(loaderFiles) || proton != (record.Account != "") {
			return errors.New("Invalid or incompatible PineconeLoader receipt")
		}
	} else if remove {
		return errors.New("No PineconeLoader receipt found")
	}
	var config *steamEdit
	if proton {
		root := steamGames(roots)[game]
		if root == "" {
			return errors.New("Could not identify a unique Steam library for this game")
		}
		config, err = planLaunch(root, &record, existing, remove)
		if err != nil {
			return err
		}
	}
	// Validate all previously owned files before moving any of them.
	newFiles := map[string][]byte{}
	oldHashes := map[string]string{}
	names := append(append([]string{}, loaderFiles...), receiptPath)
	for _, name := range names {
		path := filepath.Join(game, name)
		info, err := os.Lstat(path)
		if err == nil {
			if !existing || !info.Mode().IsRegular() {
				return fmt.Errorf("Won't overwrite %s. Remove the other loader or move the file first", name)
			}
			data, err := os.ReadFile(path)
			if err != nil || (name != receiptPath && record.Hashes[name] != fileDigest(data)) {
				return fmt.Errorf("File changed since installation: %s. Move it before continuing", name)
			}
			oldHashes[name] = fileDigest(data)
		} else if !errors.Is(err, fs.ErrNotExist) {
			return err
		}
		if remove || name == receiptPath {
			continue
		}
		src := strings.TrimPrefix(name, loaderFolder+"/")
		if src == "winhttp.dll" {
			src = arch + "/" + src
		}
		data, err := fs.ReadFile(payload, src)
		if err != nil || len(data) == 0 {
			return fmt.Errorf("Missing installer payload: %s", src)
		}
		newFiles[name] = data
		record.Hashes[name] = fileDigest(data)
	}
	if !remove {
		newFiles[receiptPath], err = json.Marshal(record)
		if err != nil {
			return err
		}
	}
	stage, err := os.MkdirTemp(game, ".pinecone-backup-")
	if err != nil {
		return err
	}
	var moved, written, created []string
	rollback := func(cause error) error {
		var failed error
		for _, name := range written {
			failed = errors.Join(failed, os.Remove(filepath.Join(game, name)))
		}
		for _, name := range moved {
			dst := filepath.Join(game, name)
			if _, err := os.Lstat(dst); !errors.Is(err, fs.ErrNotExist) {
				failed = errors.Join(failed, fmt.Errorf("Destination occupied: %s", dst))
				continue
			}
			failed = errors.Join(failed, os.Rename(filepath.Join(stage, name), dst))
		}
		for i := len(created) - 1; i >= 0; i-- {
			_ = os.Remove(created[i])
		}
		if failed != nil {
			return fmt.Errorf("%w. Recovery files in %s: %v", cause, stage, failed)
		}
		_ = os.RemoveAll(stage)
		return cause
	}
	if !remove {
		for _, dir := range loaderFolders {
			path := filepath.Join(game, dir)
			if err := os.Mkdir(path, 0755); err == nil {
				created = append(created, path)
			} else if !errors.Is(err, fs.ErrExist) {
				return rollback(err)
			}
		}
	}
	if err := idle(); err != nil {
		return rollback(err)
	}
	if existing {
		for _, name := range names {
			dst := filepath.Join(stage, name)
			if err := os.MkdirAll(filepath.Dir(dst), 0700); err != nil {
				return rollback(err)
			}
			if err := os.Rename(filepath.Join(game, name), dst); err == nil {
				moved = append(moved, name)
				info, err := os.Lstat(dst)
				if err != nil || !info.Mode().IsRegular() {
					return rollback(fmt.Errorf("File changed during installation: %s", name))
				}
				data, err := os.ReadFile(dst)
				if err != nil || fileDigest(data) != oldHashes[name] {
					return rollback(fmt.Errorf("File changed during installation: %s", name))
				}
			} else if !errors.Is(err, fs.ErrNotExist) {
				return rollback(err)
			}
		}
	}
	if !remove {
		// Write the proxy last so no game can start a partial payload.
		for i := len(names) - 1; i >= 0; i-- {
			name := names[i]
			f, err := os.OpenFile(filepath.Join(game, name), os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
			if err != nil {
				return rollback(err)
			}
			written = append(written, name)
			_, err = f.Write(newFiles[name])
			if err = errors.Join(err, f.Close()); err != nil {
				return rollback(err)
			}
		}
	}
	if config != nil {
		if err := idle(); err != nil {
			return rollback(err)
		}
		if err := config.commit(); err != nil {
			return rollback(err)
		}
	}
	return os.RemoveAll(stage)
}

// Keep source offsets so Valve's comments and unrelated keys survive verbatim.
type vdfNode struct {
	start, token, end int
	value             string
	children          map[string]*vdfNode
}

func (n *vdfNode) find(keys ...string) *vdfNode {
	for _, key := range keys {
		if n == nil {
			return nil
		}
		n = n.children[strings.ToLower(key)]
	}
	return n
}

var vdfToken = regexp.MustCompile(`^(?:[ \r\n\t]+|//[^\n]*|"(?:[^"\\]|\\.)*"|[{}]|[^ \r\n\t{}"]+)`)

func parseVDF(src string) (*vdfNode, error) {
	pos := 0
	if strings.HasPrefix(src, "\ufeff") {
		pos = 3
	}
	next := func() (string, int) {
		for pos < len(src) {
			start := pos
			t := vdfToken.FindString(src[pos:])
			if t == "" {
				return "", start
			}
			pos += len(t)
			if !strings.HasPrefix(t, "//") && strings.TrimSpace(t) != "" {
				return t, start
			}
		}
		return "", pos
	}
	unescape := strings.NewReplacer(`\\`, `\`, `\"`, `"`, `\t`, "\t", `\n`, "\n", `\r`, "\r")
	decode := func(s string) string {
		if s[0] == '"' {
			return unescape.Replace(s[1 : len(s)-1])
		}
		return s
	}
	bad := errors.New("Malformed or ambiguous Steam configuration")
	var parse func(*vdfNode, int) error
	parse = func(parent *vdfNode, depth int) error {
		if depth > 64 {
			return bad
		}
		parent.children = map[string]*vdfNode{}
		for {
			key, begin := next()
			if (depth == 0 && key == "" && pos == len(src)) || (depth > 0 && key == "}") {
				parent.end = pos
				return nil
			}
			if key == "" || key == "{" || key == "}" {
				return bad
			}
			value, offset := next()
			if value == "" || value == "}" {
				return bad
			}
			entry := &vdfNode{start: begin, token: offset, end: pos}
			if value == "{" {
				if err := parse(entry, depth+1); err != nil {
					return err
				}
			} else {
				entry.value = decode(value)
			}
			key = strings.ToLower(decode(key))
			if parent.children[key] != nil {
				return bad
			}
			parent.children[key] = entry
		}
	}
	root := new(vdfNode)
	return root, parse(root, 0)
}

func steamAccount(root string) (string, error) {
	data, err := os.ReadFile(filepath.Join(root, "config/loginusers.vdf"))
	if err != nil {
		return "", err
	}
	tree, err := parseVDF(string(data))
	if err != nil {
		return "", err
	}
	var best string
	var latest uint64
	var tied bool
	if users := tree.find("users"); users != nil {
		for key, u := range users.children {
			id, err := strconv.ParseUint(key, 10, 64)
			const base = 76561197960265728
			if err != nil || id <= base || id-base > 1<<32-1 {
				continue
			}
			var score uint64
			if n := u.find("timestamp"); n != nil {
				score, _ = strconv.ParseUint(n.value, 10, 63)
			}
			if n := u.find("mostrecent"); n != nil && n.value == "1" {
				score = 1 << 63
			}
			if len(users.children) == 1 {
				score = 1
			}
			if score > latest {
				best = strconv.FormatUint(id-base, 10)
				latest = score
				tied = false
			} else if score == latest {
				tied = true
			}
		}
	}
	if best == "" || tied {
		return "", errors.New("Open the game with the intended Steam account, then quit Steam")
	}
	return best, nil
}

type steamEdit struct{ path, before, after string }

func planLaunch(root string, r *installReceipt, existing, remove bool) (*steamEdit, error) {
	if !remove {
		account, err := steamAccount(root)
		if err != nil {
			return nil, err
		}
		if existing && r.Account != account {
			return nil, errors.New("Another Steam account owns this installation")
		}
		r.Account = account
	}
	if _, err := strconv.ParseUint(r.Account, 10, 32); err != nil {
		return nil, errors.New("Invalid Steam account in receipt")
	}
	path := filepath.Join(root, "userdata", r.Account, "config/localconfig.vdf")
	info, err := os.Lstat(path)
	if err != nil || !info.Mode().IsRegular() {
		return nil, errors.New("No Steam configuration for this account")
	}
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	src := string(data)
	tree, err := parseVDF(src)
	if err != nil {
		return nil, err
	}
	apps := tree.find("UserLocalConfigStore", "Software", "Valve", "Steam", "apps")
	if apps == nil || apps.children == nil {
		return nil, errors.New("Open Mad Games Tycoon 2 in Steam once, then quit Steam")
	}
	app := apps.find("1342330")
	option := app.find("LaunchOptions")
	if (app != nil && app.children == nil) || (option != nil && option.children != nil) {
		return nil, errors.New("Unexpected Steam launch configuration")
	}
	replace := func(start, end int, value string) *steamEdit {
		return &steamEdit{path, src, src[:start] + value + src[end:]}
	}
	if existing && option != nil && (option.value == protonPrefix || strings.HasPrefix(option.value, protonPrefix+" ")) {
		if !remove {
			return nil, nil
		}
		remainder := strings.TrimPrefix(strings.TrimPrefix(option.value, protonPrefix), " ")
		if remainder != "" || r.Previous != nil {
			return replace(option.token, option.end, strconv.Quote(remainder)), nil
		}
		if r.AddedApp && len(app.children) == 1 {
			return replace(app.start, app.end, ""), nil
		}
		return replace(option.start, option.end, ""), nil
	}
	if option != nil && (strings.Contains(strings.ToLower(option.value), "winhttp") || strings.Contains(strings.ToLower(option.value), "%command%")) {
		return nil, errors.New("MGT2 already has custom Steam launch options. Remove the wrapper in Steam before continuing")
	}
	if remove {
		return nil, nil
	}
	r.AddedApp = app == nil
	r.Previous = nil
	newValue := protonPrefix
	if option != nil {
		r.Previous = &option.value
		if option.value != "" {
			newValue += " " + option.value
		}
		return replace(option.token, option.end, strconv.Quote(newValue)), nil
	}
	line := `"LaunchOptions" ` + strconv.Quote(newValue)
	if app == nil {
		return replace(apps.end-1, apps.end-1, `"1342330" { `+line+` }`), nil
	}
	return replace(app.end-1, app.end-1, line), nil
}

func (e *steamEdit) commit() error {
	temp, err := os.CreateTemp(filepath.Dir(e.path), ".pinecone-options-")
	if err != nil {
		return err
	}
	defer os.Remove(temp.Name())
	_, err = temp.WriteString(e.after)
	if err = errors.Join(err, temp.Sync(), temp.Close()); err != nil {
		return err
	}
	if current, err := os.ReadFile(e.path); err != nil || string(current) != e.before {
		return errors.New("Steam configuration changed during installation. Quit Steam and retry")
	}
	return os.Rename(temp.Name(), e.path)
}
