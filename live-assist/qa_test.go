package main

import "testing"

func TestQuestionSets(t *testing.T) {
	set := QuestionSet{Name: "選択中", Items: []Pair{
		{"自己紹介をお願いします", "A"}, {"あなたの強みは何ですか", "B"},
		{"志望動機を教えてください", "C"}, {"研究の目的は何ですか", "D"},
		{"学生時代に力を入れたことを教えてください", "E"},
	}}
	for input, want := range map[string]string{
		"自己紹介をしてください。": "A", "あなたの長所について教えてください": "B",
		"志望理由を聞かせてください。": "C", "研究の目的について教えてください。": "D",
		"ガクチカを教えてください": "E", "趣味を教えてください": "",
		"本日は自己紹介をしました。": "", "好きな映画は何ですか": "", "研究の結果は何ですか": "",
		"自己紹介をお願いします。志望動機を教えてください。": "AC"} {
		pairs, _, generate := set.resolve(Event{English: input})
		got := ""
		for _, p := range pairs {
			got += p.Answer
		}
		if got != want || generate {
			t.Errorf("%s got %q want %q", input, got, want)
		}
	}
	set.Optimize = true
	exact, docs, generate := set.resolve(Event{English: "自己紹介をお願いします"})
	if !generate || len(exact) > 0 || len(docs) != 1 || docs[0].Text != "A" {
		t.Fatal("optimize", docs)
	}
	set.Optimize = false
	set.Fallback = true
	_, docs, generate = set.resolve(Event{English: "研究の予算はいくらですか"})
	if !generate || len(docs) != 1 || docs[0].Text != "D" {
		t.Fatal("fallback", docs)
	}
	_, _, generate = set.resolve(Event{English: "本日は晴天です。"})
	if generate {
		t.Fatal("statement")
	}
}
