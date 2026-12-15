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
func search(docs []Doc, query string) []Doc {
	type hit struct {
		d     Doc
		score float64
		tf    map[string]int
	}
	var hits []hit
	q := grams(query)
	df := map[string]int{}
	for _, d := range docs {
		r := []rune(d.Text)
		for i := 0; i < len(r); i += 550 {
			part := Doc{d.Name, string(r[i:min(i+600, len(r))])}
			tf := grams(part.Text)
			matches := map[string]int{}
			for g, n := range tf {
				if q[g] > 0 {
					matches[g] = n
					df[g]++
				}
			}
			hits = append(hits, hit{part, 0, matches})
		}
	}
	for i, h := range hits {
		for g, n := range h.tf {
			hits[i].score += math.Log(1+float64(len(hits))/float64(df[g])) * float64(n) / float64(n+1)
		}
	}
	sort.SliceStable(hits, func(i, j int) bool { return hits[i].score > hits[j].score })
	var result []Doc
	for _, h := range hits[:min(3, len(hits))] {
		if h.score > 0 {
			result = append(result, h.d)
		}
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
		return nil
	}
}
