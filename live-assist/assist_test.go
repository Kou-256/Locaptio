package main

import (
	"context"
	"fmt"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

const sample = "今回の研究では、どうしてベイズ最適化を採用したのでしょうか。従来手法と比較したメリットも教えてください。"

func TestQuestions(t *testing.T) {
	for input, n := range map[string]int{sample: 2, "本日は終了です。": 0, "理由を聞かせてください": 1, "How did it go": 1, "いつまでに必要ですか": 1} {
		if len(questions(input)) != n {
			t.Error(input)
		}
	}
}
func TestUpdates(t *testing.T) {
	var s State
	e := Event{Id: 1, English: sample}
	if s.accept(e, Config{}) {
		t.Fatal("interim")
	}
	e.Final = true
	if !s.accept(e, Config{}) || s.accept(e, Config{}) {
		t.Fatal("duplicate")
	}
	e.Revision = 3
	e.English = sample + "！"
	if s.accept(e, Config{}) {
		t.Fatal("punctuation")
	}
	e.Revision = 2
	e.English = "変更です"
	if s.accept(e, Config{}) {
		t.Fatal("stale")
	}
	e.Revision = 4
	if !s.accept(e, Config{}) || len(s.history) != 1 {
		t.Fatal("replace")
	}
	for i := 2; i < 600; i++ {
		s.accept(Event{Id: int64(i), English: fmt.Sprint("資料", i), Final: true}, Config{})
	}
	if len(s.history) > 32 || len(s.seen) > 512 {
		t.Fatal("unbounded")
	}
}
func TestModes(t *testing.T) {
	if strings.Contains(instructions([]string{"質問"}, ""), "経歴") || !strings.Contains(instructions([]string{"質問", "回答"}, ""), "根拠不足") {
		t.Fatal("mode")
	}
	var s State
	if s.accept(Event{Final: true, English: "本日の議題です"}, Config{Trigger: "question"}) {
		t.Fatal("trigger")
	}
}
func TestJapanese(t *testing.T) {
	d := search([]Doc{{Name: "別件", Text: "果実と野菜"}, {Name: "研究", Text: "ベイズ最適化で試行回数を削減"}}, sample)
	if len(d) != 1 || d[0].Name != "研究" {
		t.Fatal(d)
	}
}
func TestGenerationLimit(t *testing.T) {
	for _, stream := range []bool{true, false} {
		server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			if stream {
				fmt.Fprintln(w, `data: {"choices":[{"delta":{"content":"途中で"}}]}
data: {"choices":[{"delta":{},"finish_reason":"length"}]}
data: [DONE]`)
			} else {
				fmt.Fprint(w, `{"choices":[{"message":{"content":"途中で"},"finish_reason":"length"}]}`)
			}
		}))
		var u Usage
		result := ""
		err := infer(context.Background(), Config{Base: server.URL, Stream: stream}, "s", "d", &u, func(p string) { result += p })
		server.Close()
		if err == nil || err.Error() != "未完 • APIの生成上限に達しました" || result != "途中で" || u.Requests != 1 {
			t.Fatal(err, result, u)
		}
	}
}

func TestProvider(t *testing.T) {
	for _, stream := range []bool{true, false} {
		server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			if r.URL.Path != "/v1/chat/completions" || r.Header.Get("Authorization") != "Bearer fake" {
				t.Error("request")
			}
			if stream {
				fmt.Fprintln(w, `data: {"choices":[{"delta":{"content":"試"}}]}
data: {"choices":[{"delta":{"content":"験"}}],"x_groq":{"usage":{"prompt_tokens":10,"completion_tokens":2}}}
data: [DONE]`)
			} else {
				fmt.Fprint(w, `{"choices":[{"message":{"content":"試験"}}],"usage":{"prompt_tokens":10,"completion_tokens":2}}`)
			}
		}))
		var u Usage
		c := Config{Base: server.URL + "/v1", Key: "fake", Stream: stream, InputPrice: 1, OutputPrice: 2, Budget: 0.00001}
		result := ""
		err := infer(context.Background(), c, "s", "d", &u, func(p string) { result += p })
		if err != nil || result != "試験" || u.Input != 10 || u.Cost != 0.000014 {
			t.Fatal(err, result, u)
		}
		if infer(context.Background(), c, "", "", &u, nil) == nil || u.Requests != 1 {
			t.Fatal("budget")
		}
		server.Close()
	}
}
func TestCancel(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), time.Millisecond)
	defer cancel()
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { time.Sleep(50 * time.Millisecond) }))
	defer server.Close()
	if infer(ctx, Config{Base: server.URL}, "", "", &Usage{}, nil) == nil {
		t.Fatal("timeout")
	}
}
func BenchmarkQuestions(b *testing.B) {
	for i := 0; i < b.N; i++ {
		questions(sample)
	}
}
func BenchmarkSearch(b *testing.B) {
	docs := make([]Doc, 100)
	for i := range docs {
		docs[i] = Doc{Name: "研究", Text: strings.Repeat(sample, 10)}
	}
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		search(docs, sample)
	}
}

func TestLedger(t *testing.T) {
	now := time.Now()
	path := t.TempDir() + "/usage.json"
	l, err := readLedger(path, now)
	if err != nil {
		t.Fatal(err)
	}
	u := Usage{Input: 10, Output: 20, Requests: 1, Cost: 2}
	c := Config{Model: "model", Base: "https://example.org/v1", Modes: []string{"質問", "回答"}}
	if err = l.record(path, now, c, Usage{}, &u); err != nil {
		t.Fatal(err)
	}
	l, err = readLedger(path, now)
	if err != nil {
		t.Fatal(err)
	}
	var v Usage
	l.totals(&v, now)
	if v.Month != 2 || v.Day != 2 || len(l.Entries) != 1 {
		t.Fatal(v)
	}
}
func TestRemember(t *testing.T) {
	var s State
	s.remember(strings.Repeat("文", 700) + "【累積】決定")
	if len([]rune(s.answer)) != 500 || s.summary != "決定" {
		t.Fatal("summary")
	}
}
func TestBackoff(t *testing.T) {
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") == "Bearer retry" {
			w.WriteHeader(429)
			return
		}
		w.WriteHeader(401)
	}))
	defer server.Close()
	var u Usage
	ctx, cancel := context.WithTimeout(context.Background(), 200*time.Millisecond)
	defer cancel()
	err := infer(ctx, Config{Base: server.URL, Key: "retry", Retries: 1}, "", "", &u, nil)
	if err == nil || u.Requests != 1 || strings.Contains(err.Error(), "retry") {
		t.Fatal(err, u)
	}
	err = infer(context.Background(), Config{Base: server.URL, Retries: 1}, "", "", &u, nil)
	if err == nil || err.Error() != "HTTP 401" || u.Requests != 2 {
		t.Fatal(err, u)
	}
}

func TestInterviewQuestions(t *testing.T) {
	for input, want := range map[string]int{
		"数分間切り替え作業をさせていただきますのであらかじめご了承ください": 0,
		"ビデオについては常時オフでご参加ください。":             0,
		"よろしくお願いします。":                       0, "画面が見えますか？": 0, "なぜ採用したのかを説明します。": 0,
		"自己紹介をお願いします。": 1, "研究内容を教えてください。": 1, "何を学びましたか。": 1,
		"お待ちください。志望動機は？": 1, "研究で工夫した点をお聞かせください": 1,
	} {
		if len(questions(input)) != want {
			t.Errorf("unexpected detection %s", input)
		}
	}
}

func TestContextRequest(t *testing.T) {
	for _, q := range []string{"あなたの研究内容を教えてください。", "あなたの研究内容を 教えて 下さい。"} {
		if len(questions(q)) != 1 {
			t.Fatal(q)
		}
	}
	q := completeRequest("教えてください。", []Event{{English: "あなたの研究内容を"}})
	if q != "あなたの研究内容を教えてください。" {
		t.Fatal(q)
	}
	if !ambiguous("その点をもう少し詳しく。") || ambiguous("あらかじめご了承ください。") {
		t.Fatal("context gate")
	}
}

func TestInterviewTurns(t *testing.T) {
	const team = "ではあなたが、今までチームで取り組んできた経験をお聞かせください。"
	for _, lead := range []string{"あ聞こえてますか\\\n", "聞こえますか？", "あ、聞こえていますか。", "あ聞こえてますか、"} {
		q := questions(lead + team)
		if len(q) != 1 || q[0] != team {
			t.Errorf("unexpected %q", q)
		}
	}
	for _, line := range []string{"あ聞こえてますか", "音声聞こえていますか？", "しばらくお待ちください。"} {
		if isQuestion(line) || ambiguous(line) {
			t.Errorf("noise %s", line)
		}
	}
	for _, line := range []string{"チームでの役割をお聞かせ下さい", "研究についてお話しいただければと思います。", "志望理由について具体的にお願いいたします。", "ガクチカを一つお願いします。", "志望動機について伺えればと思います。", "最後に、何かご質問はございますでしょうか"} {
		if !isQuestion(line) {
			t.Errorf("miss %s", line)
		}
	}
	if !isReverseQuestion("最後に何か質問はありますか？") || isReverseQuestion("研究の経験はありますか？") {
		t.Fatal("reverse")
	}
}

func TestDirectRequests(t *testing.T) {
	for _, text := range []string{"教えてください。", "研究を教えて、下さいね。", "おしえて ください。", "強みを教えて頂ければ。", "研究を教え。てください。"} {
		if len(questions(text)) != 1 {
			t.Error(text)
		}
	}
	if q := questions("研究の内容を。教えてください。"); len(q) != 1 || q[0] != "研究の内容を教えてください。" {
		t.Error(q)
	}
	if isQuestion("教えてくださいと言われました。") {
		t.Fatal("reported speech")
	}
	var s State
	for _, id := range []int64{1, 2} {
		e := Event{Id: id, English: "教えてください。", Final: true}
		if !s.accept(e, Config{}) || s.accept(e, Config{}) {
			t.Fatal(id)
		}
	}
}
