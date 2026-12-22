package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"math"
	"net/http"
	"net/url"
	"sort"
	"strings"
	"time"
)

// 空白区切りのない日本語も照合できるよう文字2-gramの文書頻度を使う。
func grams(s string) map[string]int {
	r := []rune(norm(s))
	m := map[string]int{}
	for i := 1; i < len(r); i++ {
		m[string(r[i-1:i+1])]++
	}
	return m
}

// 適用時に索引を一度だけ構築し、質問に含まれる語の掲載箇所だけを調べる。
type posting struct{ id, count int }
type docIndex struct {
	parts    []Doc
	postings map[string][]posting
}

func buildIndex(docs []Doc) docIndex {
	idx := docIndex{postings: map[string][]posting{}}
	for _, d := range docs {
		r := []rune(d.Text)
		for i := 0; i < len(r); i += 550 {
			part := d
			part.Text = string(r[i:min(i+600, len(r))])
			id := len(idx.parts)
			idx.parts = append(idx.parts, part)
			for g, n := range grams(synonyms.Replace(norm(part.Name + " " + part.Text))) {
				idx.postings[g] = append(idx.postings[g], posting{id, n})
			}
		}
	}
	return idx
}
func search(docs []Doc, query string) []Doc { return buildIndex(docs).search(query, false) }
func (idx docIndex) search(query string, onlySelf bool) []Doc {
	scores := make([]float64, len(idx.parts))
	for g := range grams(synonyms.Replace(norm(query))) {
		entries := idx.postings[g]
		if len(entries) == 0 {
			continue
		}
		weight := math.Log(1 + float64(len(idx.parts))/float64(len(entries)))
		for _, p := range entries {
			scores[p.id] += weight * float64(p.count) / float64(p.count+1)
		}
	}
	var hits []int
	for i, v := range scores {
		if v > 0 && (!onlySelf || idx.parts[i].Role == "自分の資料") {
			hits = append(hits, i)
		}
	}
	sort.SliceStable(hits, func(i, j int) bool { return scores[hits[i]] > scores[hits[j]] })
	var result []Doc
	for _, id := range hits[:min(3, len(hits))] {
		result = append(result, idx.parts[id])
	}
	return result
}

// 長い断片でも質問に近い部分が最初に読めるようにする。
func excerpt(text, query string) string {
	r := []rune(text)
	if len(r) <= 160 {
		return text
	}
	q := grams(synonyms.Replace(norm(query)))
	best, score := 0, 0
	for i := 0; i < len(r); i += 80 {
		n := 0
		for g := range grams(synonyms.Replace(norm(string(r[i:min(i+160, len(r))])))) {
			if q[g] > 0 {
				n++
			}
		}
		if n > score {
			best, score = i, n
		}
	}
	result := string(r[best:min(best+160, len(r))])
	if best > 0 {
		result = "…" + result
	}
	if best+160 < len(r) {
		result += "…"
	}
	return result
}

type Usage struct {
	Day, Month                      float64
	Estimated                       bool
	Requests, Input, Output, Cached int
	Cost                            float64
}
type tokens struct {
	Input   int `json:"prompt_tokens"`
	Output  int `json:"completion_tokens"`
	Details struct {
		Cached int `json:"cached_tokens"`
	} `json:"prompt_tokens_details"`
}

func (u *Usage) add(t tokens, c Config) {
	u.Input += t.Input
	u.Output += t.Output
	u.Cached += t.Details.Cached
	u.Cost += (float64(t.Input-t.Details.Cached)*c.InputPrice + float64(t.Details.Cached)*c.CachePrice + float64(t.Output)*c.OutputPrice) / 1e6
}

var client = http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}

func infer(ctx context.Context, c Config, system, data string, u *Usage, emit func(string)) error {
	endpoint, err := url.Parse(strings.TrimRight(c.Base, "/") + "/chat/completions")
	if err != nil || endpoint.User != nil || endpoint.RawQuery != "" || endpoint.Fragment != "" || endpoint.Scheme != "https" && !(endpoint.Scheme == "http" && (endpoint.Hostname() == "127.0.0.1" || endpoint.Hostname() == "::1")) {
		return errors.New("HTTPS またはループバック指定が必要です")
	}
	if c.Budget > 0 && max(u.Month, u.Cost) >= c.Budget {
		return errors.New("予算上限")
	}
	body := map[string]any{"model": c.Model, "stream": c.Stream, "max_completion_tokens": c.Tokens, "messages": []map[string]string{{"role": "system", "content": system}, {"role": "user", "content": data}}}
	if c.Stream && endpoint.Hostname() == "api.openai.com" {
		body["stream_options"] = map[string]bool{"include_usage": true}
	}
	if c.Temperature != nil {
		body["temperature"] = *c.Temperature
	}
	if c.Reasoning != "" {
		body["reasoning_effort"] = c.Reasoning
	}
	b, _ := json.Marshal(body)
	for i := 0; ; i++ {
		req, err := http.NewRequestWithContext(ctx, "POST", endpoint.String(), bytes.NewReader(b))
		if err != nil {
			return errors.New("URL エラー")
		}
		req.Header.Set("Content-Type", "application/json")
		if c.Key != "" {
			req.Header.Set("Authorization", "Bearer "+c.Key)
		}
		u.Requests++
		res, err := client.Do(req)
		if err != nil {
			return errors.New("通信失敗・タイムアウト")
		}
		if res.StatusCode != 200 {
			res.Body.Close()
			if (res.StatusCode == 429 || res.StatusCode >= 500) && i < min(c.Retries, 4) {
				select {
				case <-ctx.Done():
					return ctx.Err()
				case <-time.After(time.Second << i):
					continue
				}
			}
			return fmt.Errorf("HTTP %d", res.StatusCode)
		}
		defer res.Body.Close()
		var finish string
		var output strings.Builder
		var t tokens
		parse := func(line []byte) error {
			var v struct {
				Choices []struct {
					Delta, Message struct{ Content string }
					Finish         string `json:"finish_reason"`
				}
				Usage *tokens
				Groq  struct{ Usage *tokens } `json:"x_groq"`
			}
			if json.Unmarshal(line, &v) != nil {
				return errors.New("不正なAPI応答")
			}
			if v.Groq.Usage != nil {
				t = *v.Groq.Usage
			}
			if v.Usage != nil {
				t = *v.Usage
			}
			if len(v.Choices) > 0 {
				ch := v.Choices[0]
				if ch.Finish != "" {
					finish = ch.Finish
				}
				p := ch.Delta.Content + ch.Message.Content
				if p != "" {
					output.WriteString(p)
					emit(p)
				}
			}
			return nil
		}
		rd := io.LimitReader(res.Body, 4<<20)
		if c.Stream {
			sc := bufio.NewScanner(rd)
			sc.Buffer(nil, 1<<20)
			done := false
			for sc.Scan() {
				line := sc.Text()
				if !strings.HasPrefix(line, "data:") {
					continue
				}
				line = strings.TrimSpace(line[5:])
				if line == "[DONE]" {
					done = true
					break
				}
				if err := parse([]byte(line)); err != nil {
					return err
				}
			}
			if !done {
				return errors.New("ストリーム中断")
			}
		} else {
			raw, _ := io.ReadAll(rd)
			if err := parse(raw); err != nil {
				return err
			}
		}
		if output.Len() == 0 {
			return errors.New("応答なし")
		}
		if t.Input == 0 {
			u.Estimated = true
			t.Input = len([]rune(system + data))
			t.Output = len([]rune(output.String()))
		}
		u.add(t, c)
		if finish == "length" {
			return errors.New("未完 • APIの生成上限に達しました")
		}
		if finish != "" && finish != "stop" {
			return errors.New("未完 • APIが生成を中断しました")
		}
		return nil
	}
}
