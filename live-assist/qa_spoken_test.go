package main

import "testing"

func TestSpokenCaptions(t *testing.T) {
	set := QuestionSet{Items: []Pair{
		{"自己紹介をお願いします", "intro"},
		{"他の機器メーカーと比べて当社のどこに魅力を感じましたか", "compare"},
		{"研究内容を教えてください", "overview"},
		{"専門外の人にも分かるように研究を説明してください", "simple"},
	}}
	for _, tc := range []struct {
		parts []string
		want  string
	}{
		{[]string{"紹介をお願いします。"}, "intro"},
		{[]string{"ほかの機器メーカーと比べて", "当社のどこに魅力を感じましたか"}, "compare"},
		{[]string{"専門外の人にも分。", "かるように研究を。", "説明してください。"}, "simple"},
		{[]string{"研究の内容を", "資料がありますので", "ここを見て", "などを交えて", "説明をいただけますでしょうか"}, "overview"},
		{[]string{"研究内容を教えてくださ", "い"}, "overview"},
	} {
		var h []Event
		for j, q := range tc.parts {
			h = append(h, Event{Id: int64(j + 1), English: q, Final: true})
		}
		last := len(h) - 1
		e := h[last]
		e.English = set.spokenQuestion(e, h[:last])
		hits, _, _ := set.resolve(e)
		if len(hits) != 1 || hits[0].Answer != tc.want {
			t.Errorf("%v -> %q: %v", tc.parts, e.English, hits)
		}
	}
	e := Event{Id: 2, English: "説明をいただけますでしょうか", Final: true, Time: "10:05:00"}
	if set.spokenQuestion(e, []Event{{Id: 1, English: "研究の内容を", Time: "10:00:00"}}) != e.English {
		t.Fatal("stale topic")
	}
}

func TestExplicitReverseTopic(t *testing.T) {
	set := QuestionSet{Items: []Pair{
		{"製品化について質問はありますか", "製品化の課題は何ですか？"},
		{"共同研究について質問はありますか", "共同研究の課題は何ですか？"},
		{"検査について質問はありますか", "検査の方法は何ですか？"},
		{"分析について質問はありますか", "分析の方法は何ですか？"},
	}}
	got := set.recommend("製品化について質問がありますか", nil, map[string]int64{set.Items[0].Question: 1}, 2)
	if len(got) != 3 || got[0].Question != set.Items[0].Question {
		t.Fatal(got)
	}
}
