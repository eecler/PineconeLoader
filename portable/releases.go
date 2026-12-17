package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"runtime"
	"slices"
	"strconv"
	"strings"
	"time"
)

const (
	currentRelease = "v0.2.0-beta.2"
	releaseRepo    = "eecler/PineconeLoader"
	releaseAPI     = "https://api.github.com/repos/" + releaseRepo + "/releases/latest"
)

type releaseAsset struct {
	Name   string
	Digest string
	Size   int64
	URL    string `json:"browser_download_url"`
}

type githubRelease struct {
	Tag               string `json:"tag_name"`
	Draft, Prerelease bool
	Assets            []releaseAsset
}

func releaseVersion(tag string) ([]uint64, error) {
	fields := strings.Split(strings.TrimPrefix(tag, "v"), ".")
	if !strings.HasPrefix(tag, "v") || len(fields) != 3 {
		return nil, errors.New("Expected a vX.Y.Z release tag")
	}
	version := make([]uint64, 3)
	for i, value := range fields {
		n, err := strconv.ParseUint(value, 10, 64)
		if err != nil || strconv.FormatUint(n, 10) != value {
			return nil, errors.New("Invalid release tag")
		}
		version[i] = n
	}
	return version, nil
}

func (r githubRelease) update(platform string) (string, releaseAsset, error) {
	var empty releaseAsset
	if r.Draft || r.Prerelease {
		return "", empty, nil
	}
	if r.Tag == currentRelease {
		return "", empty, nil
	}
	base, _, beta := strings.Cut(currentRelease, "-beta.")
	current, err := releaseVersion(base)
	if err != nil {
		return "", empty, err
	}
	latest, err := releaseVersion(r.Tag)
	if err != nil || slices.Compare(latest, current) < 0 || (!beta && slices.Equal(latest, current)) {
		return "", empty, err
	}
	filename := map[string]string{"windows": "PineconeLoader-Windows.zip", "linux": "PineconeLoader-Linux.tar.gz"}[platform]
	if filename == "" {
		return "", empty, errors.New("Unsupported platform")
	}
	var matched releaseAsset
	for _, asset := range r.Assets {
		if asset.Name != filename {
			continue
		}
		hash, ok := strings.CutPrefix(asset.Digest, "sha256:")
		b, err := hex.DecodeString(hash)
		if !ok || err != nil || len(b) != sha256.Size || asset.Size <= 0 || asset.Size > 64<<20 ||
			asset.URL != "https://github.com/"+releaseRepo+"/releases/download/"+r.Tag+"/"+filename || matched.Name != "" {
			return "", empty, errors.New("Invalid release asset metadata")
		}
		matched = asset
	}
	if matched.Name == "" {
		return "", empty, errors.New("No release package found for this platform")
	}
	return r.Tag, matched, nil
}

func releaseRedirect(req *http.Request, via []*http.Request) error {
	u := req.URL
	if len(via) >= 5 || u.Scheme != "https" || u.User != nil ||
		(u.Host != "release-assets.githubusercontent.com" && u.Host != "objects.githubusercontent.com") {
		return errors.New("Unexpected GitHub release redirect")
	}
	return nil
}

func releaseGET(url string, timeout time.Duration) (io.ReadCloser, error) {
	req, err := http.NewRequest(http.MethodGet, url, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "PineconeLoader/"+currentRelease)
	client := http.Client{Timeout: timeout, CheckRedirect: releaseRedirect}
	if url == releaseAPI {
		req.Header.Set("Accept", "application/vnd.github+json")
		client.CheckRedirect = func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }
	}
	resp, err := client.Do(req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode != http.StatusOK {
		resp.Body.Close()
		return nil, fmt.Errorf("GitHub returned HTTP %d", resp.StatusCode)
	}
	return resp.Body, nil
}

func latestUpdate() (string, releaseAsset, error) {
	body, err := releaseGET(releaseAPI, 12*time.Second)
	if err != nil {
		return "", releaseAsset{}, err
	}
	defer body.Close()
	var release githubRelease
	if err := json.NewDecoder(io.LimitReader(body, 1<<20)).Decode(&release); err != nil {
		return "", releaseAsset{}, err
	}
	return release.update(runtime.GOOS)
}

func checkUpdate() (string, error) {
	tag, _, err := latestUpdate()
	return tag, err
}

func downloadUpdate() (string, error) {
	tag, asset, err := latestUpdate()
	if err != nil {
		return "", err
	}
	if tag == "" {
		return "", errors.New("No newer stable release available")
	}
	home, err := os.UserHomeDir()
	if err != nil {
		return "", err
	}
	body, err := releaseGET(asset.URL, 2*time.Minute)
	if err != nil {
		return "", err
	}
	defer body.Close()
	return asset.save(body, filepath.Join(home, "Downloads"), tag)
}

// Write privately and publish the archive name only after validating the bytes.
func (asset releaseAsset) save(body io.Reader, downloads, tag string) (string, error) {
	if err := os.MkdirAll(downloads, 0755); err != nil {
		return "", err
	}
	dir, err := os.MkdirTemp(downloads, "PineconeLoader-"+tag+"-")
	if err != nil {
		return "", err
	}
	temp := filepath.Join(dir, "download.part")
	dest := filepath.Join(dir, asset.Name)
	file, err := os.OpenFile(temp, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		os.Remove(dir)
		return "", err
	}
	defer os.Remove(dir) // Only succeeds if empty on failure.
	defer os.Remove(temp)
	h := sha256.New()
	n, err := io.Copy(io.MultiWriter(file, h), io.LimitReader(body, asset.Size+1))
	if err = errors.Join(err, file.Close()); err != nil {
		return "", err
	}
	if n != asset.Size || !strings.EqualFold("sha256:"+hex.EncodeToString(h.Sum(nil)), asset.Digest) {
		return "", errors.New("Download size or SHA-256 mismatch. Archive discarded")
	}
	if err := os.Rename(temp, dest); err != nil {
		return "", err
	}
	return dest, nil
}
