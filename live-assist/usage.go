package main

import (
	"encoding/json"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"time"
)

// 合算リクエストをモードごとに重複計上しない。入力、URLパス、認証情報は記録しない。
type ledger struct {
	Month   string
	Entries map[string]Usage
}

func readLedger(path string, now time.Time) (ledger, error) {
	var l ledger
	b, err := os.ReadFile(path)
	if err == nil {
		err = json.Unmarshal(b, &l)
	}
	if err != nil && !os.IsNotExist(err) {
		return l, err
	}
	if l.Month != now.Format("2006-01") || l.Entries == nil {
		l = ledger{now.Format("2006-01"), map[string]Usage{}}
	}
	return l, nil
}
func (l ledger) totals(u *Usage, now time.Time) {
	u.Day = 0
	u.Month = 0
	for k, v := range l.Entries {
		u.Month += v.Cost
		if strings.HasPrefix(k, now.Format("2006-01-02")) {
			u.Day += v.Cost
		}
	}
}
func (l ledger) record(path string, now time.Time, c Config, before Usage, u *Usage) error {
	base, err := url.Parse(c.Base)
	if err != nil {
		return err
	}
	k := strings.Join([]string{now.Format("2006-01-02"), base.Hostname(), c.Model, strings.Join(c.Modes, "+")}, "|")
	v := l.Entries[k]
	v.Requests += u.Requests - before.Requests
	v.Input += u.Input - before.Input
	v.Output += u.Output - before.Output
	v.Cached += u.Cached - before.Cached
	v.Cost += u.Cost - before.Cost
	l.Entries[k] = v
	l.totals(u, now)
	b, err := json.Marshal(l)
	if err != nil {
		return err
	}
	if err = os.MkdirAll(filepath.Dir(path), 0700); err != nil {
		return err
	}
	tmp := path + ".tmp"
	if err = os.WriteFile(tmp, b, 0600); err != nil {
		return err
	}
	return os.Rename(tmp, path)
}
