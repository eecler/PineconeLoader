//go:build packaged

package main

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestLocalOnly(t *testing.T) {
	const host = "127.0.0.1:30818"
	h := handler(host, "secret", func() {})
	for _, c := range []struct {
		host, origin, token string
		status              int
	}{
		{host, "http://" + host, "secret", 200},
		{"evil.example", "http://" + host, "secret", 403},
		{host, "http://example.org", "secret", 403},
		{host, "http://" + host, "", 403},
	} {
		r := httptest.NewRequest(http.MethodPost, "http://"+c.host+"/api", strings.NewReader(`{"Action":"ping"}`))
		r.Header.Set("Origin", c.origin)
		r.Header.Set("X-Pinecone", c.token)
		w := httptest.NewRecorder()
		h.ServeHTTP(w, r)
		if w.Code != c.status {
			t.Errorf("got %d expected %d", w.Code, c.status)
		}
	}
}
