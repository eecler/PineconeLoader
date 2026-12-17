package main

import (
	"crypto/sha256"
	"fmt"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func validRelease() githubRelease {
	r := githubRelease{Tag: "v0.10.0"}
	for _, name := range []string{"PineconeLoader-Linux.tar.gz", "PineconeLoader-Windows.zip"} {
		r.Assets = append(r.Assets, releaseAsset{Name: name, Size: 3, Digest: fmt.Sprintf("sha256:%x", sha256.Sum256([]byte("abc"))), URL: "https://github.com/eecler/PineconeLoader/releases/download/" + r.Tag + "/" + name})
	}
	return r
}

func TestReleaseSelection(t *testing.T) {
	for i, platform := range []string{"linux", "windows"} {
		r := validRelease()
		tag, a, err := r.update(platform)
		if err != nil || tag != r.Tag || a != r.Assets[i] {
			t.Fatal(tag, a, err)
		}
	}
	if base, _, beta := strings.Cut(currentRelease, "-beta."); beta {
		r := validRelease()
		for i := range r.Assets {
			r.Assets[i].URL = strings.Replace(r.Assets[i].URL, r.Tag, base, 1)
		}
		r.Tag = base
		if tag, _, err := r.update("linux"); err != nil || tag != base {
			t.Fatal("stable upgrade from beta", tag, err)
		}
	}
	for _, tag := range []string{"v0.0.42", "v0.1.1", currentRelease} {
		if result, _, err := (githubRelease{Tag: tag}).update("linux"); err != nil || result != "" {
			t.Fatal(tag, err)
		}
	}
	for _, r := range []githubRelease{{Draft: true}, {Prerelease: true}} {
		if tag, _, err := r.update("linux"); tag != "" || err != nil {
			t.Fatal(tag, err)
		}
	}
	for _, tag := range []string{"1.2.3", "v0.1.0-beta", "v01.01.0", "v2.0.0/../../x", "v1.-1.1", "v1.0"} {
		if _, err := releaseVersion(tag); err == nil {
			t.Fatal(tag)
		}
	}
	for _, change := range []func(*githubRelease){
		func(r *githubRelease) { r.Assets = nil },
		func(r *githubRelease) { r.Assets = append(r.Assets, r.Assets[0]) },
		func(r *githubRelease) { r.Assets[0].URL = "https://example.com/archive" },
		func(r *githubRelease) { r.Assets[0].Size = 65 << 20 },
		func(r *githubRelease) { r.Assets[0].Digest = "sha256:invalid" },
	} {
		r := validRelease()
		change(&r)
		if _, _, err := r.update("linux"); err == nil {
			t.Fatal("accepted malformed release")
		}
	}
}

func TestReleaseDownload(t *testing.T) {
	r := validRelease()
	a := r.Assets[0]
	dir := t.TempDir()
	for _, bad := range []string{"ab", "bad", "abcd"} {
		if _, err := a.save(strings.NewReader(bad), dir, r.Tag); err == nil {
			t.Fatal("saved corrupt archive")
		}
		if files, err := os.ReadDir(dir); err != nil || len(files) != 0 {
			t.Fatal(files, err)
		}
	}
	var prev string
	for i := 0; i < 2; i++ {
		path, err := a.save(strings.NewReader("abc"), dir, r.Tag)
		if err != nil || path == prev || filepath.Base(path) != a.Name {
			t.Fatal(path, err)
		}
		if data, err := os.ReadFile(path); err != nil || string(data) != "abc" {
			t.Fatal(err)
		}
		prev = path
	}
}

func TestReleaseRedirect(t *testing.T) {
	for url, ok := range map[string]bool{"https://release-assets.githubusercontent.com/asset": true, "http://release-assets.githubusercontent.com/asset": false, "https://evil@objects.githubusercontent.com": false, "https://objects.githubusercontent.com.example.com/asset": false} {
		req, err := http.NewRequest("GET", url, nil)
		if err != nil || (releaseRedirect(req, nil) == nil) != ok {
			t.Fatal(url, err)
		}
	}
}
