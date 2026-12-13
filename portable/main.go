//go:build packaged

package main

import (
	"crypto/rand"
	"embed"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io/fs"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sort"
	"sync"
	"time"
)

//go:embed index.html app.js style.css
var web embed.FS

//go:embed payload/icon.png payload/doorstop_config.ini payload/x64/winhttp.dll payload/x86/winhttp.dll payload/core/Mgt2.Loader.dll payload/core/Mgt2.Api.dll payload/core/0Harmony.dll payload/licenses/UnityDoorstop.txt payload/licenses/Harmony.txt
var bundle embed.FS

func openTarget(target string) error {
	if runtime.GOOS == "windows" {
		return exec.Command(filepath.Join(os.Getenv("SystemRoot"), "explorer.exe"), target).Start()
	}
	if runtime.GOOS == "darwin" {
		return exec.Command("/usr/bin/open", target).Start()
	}
	return exec.Command("xdg-open", target).Start()
}

type reply struct {
	Games     []string
	Installed bool
	Result    string
	Error     string
	Platform  string
}

func operation(command, game string) (reply, error) {
	out := reply{Platform: runtime.GOOS}
	var err error
	switch command {
	case "init":
		out.Games = discover()
		sort.Strings(out.Games)
		if len(out.Games) == 1 {
			game = out.Games[0]
		}
	case "refresh":
	case "install":
		payload, e := fs.Sub(bundle, "payload")
		if e != nil {
			return out, e
		}
		err = install(game, payload)
	case "uninstall":
		err = uninstall(game)
	case "folder":
		if _, err = architecture(game); err == nil && installed(game) {
			err = openTarget(filepath.Join(game, loaderFolder, "Mods"))
		}
	case "check":
		out.Result, err = checkUpdate()
	case "download":
		out.Result, err = downloadUpdate()
		if err == nil {
			_ = openTarget(filepath.Dir(out.Result))
		}
	case "ping":
		return out, nil
	default:
		return out, errors.New("Unknown action")
	}
	if filepath.IsAbs(game) {
		out.Installed = installed(game)
	}
	return out, err
}

func handler(host, token string, heartbeat func()) http.Handler {
	mux := http.NewServeMux()
	var edit sync.Mutex
	mux.HandleFunc("POST /api", func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("X-Pinecone") != token || r.Header.Get("Origin") != "http://"+host {
			http.Error(w, "Forbidden", 403)
			return
		}
		var in struct{ Action, Game string }
		if json.NewDecoder(http.MaxBytesReader(w, r.Body, 16384)).Decode(&in) != nil {
			http.Error(w, "Bad request", 400)
			return
		}
		heartbeat()
		if in.Action == "install" || in.Action == "uninstall" {
			edit.Lock()
			defer edit.Unlock()
		}
		out, err := operation(in.Action, in.Game)
		if err != nil {
			out.Error = err.Error()
		}
		w.Header().Set("Content-Type", "application/json")
		json.NewEncoder(w).Encode(out)
	})
	mux.HandleFunc("GET /icon.png", func(w http.ResponseWriter, r *http.Request) {
		data, _ := bundle.ReadFile("payload/icon.png")
		w.Header().Set("Content-Type", "image/png")
		w.Write(data)
	})
	mux.Handle("GET /", http.FileServer(http.FS(web)))
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Host != host {
			http.Error(w, "Invalid host", 403)
			return
		}
		w.Header().Set("Content-Security-Policy", "default-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'none'; form-action 'none'")
		w.Header().Set("Referrer-Policy", "no-referrer")
		w.Header().Set("Cache-Control", "no-store")
		mux.ServeHTTP(w, r)
	})
}

func main() {
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		panic(err)
	}
	var key [32]byte
	if _, err = rand.Read(key[:]); err != nil {
		panic(err)
	}
	token := hex.EncodeToString(key[:])
	host := listener.Addr().String()
	idle := time.AfterFunc(3*time.Minute, func() { listener.Close() })
	server := http.Server{Handler: handler(host, token, func() { idle.Reset(3 * time.Minute) }), ReadTimeout: 10 * time.Second, WriteTimeout: 3 * time.Minute}
	url := "http://" + host + "/#" + token
	if err = openTarget(url); err != nil {
		fmt.Fprintln(os.Stderr, "Open PineconeLoader in your browser:", url)
	}
	_ = server.Serve(listener)
}
