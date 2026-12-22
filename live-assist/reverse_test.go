package main

import (
	"strings"
	"testing"
)

func TestInterviewRecommendations(t *testing.T) {
	set := QuestionSet{Items: []Pair{
		{"自己紹介をお願いします", "私は学生です。"},
		{"最後に何か質問はありますか？", "試料の設置方法について伺えますか？"},
		{"ほかに何か質問はありますか？", "粉末の蛍光を測るときの注意点を教えてください。"},
		{"検査について聞きたいことはありますか？", "半導体の欠陥を検査で見分ける方法は何ですか？"},
		{"開発について質問はありますか？", "ロボットの制御について教えてください。"},
		{"何かご質問はありますか", "試料の設置方法について伺えますか？"},
	}}
	shown := map[string]int64{}
	history := []Event{{English: "半導体の歩留まりを改善しました。"}}
	prompt := "では、最後に何か質問はありますか？"
	first := set.recommend(prompt, history, shown, 10)
	if len(first) != 3 || !strings.Contains(first[0].Answer, "半導体") {
		t.Fatal(first)
	}
	for _, p := range first {
		shown[p.Question] = 10
	}
	next := set.recommend("他にご質問はございますか", history, shown, 11)
	if len(next) != 3 || shown[next[0].Question] != 0 {
		t.Fatal(next)
	}
	if set.recommend("チームで活動した経験はありますか？", history, nil, 2) != nil {
		t.Fatal("not an invitation")
	}
	history = append(history, Event{English: set.Items[3].Answer})
	for _, p := range set.recommend(prompt, history, nil, 12) {
		if p.Question == set.Items[3].Question {
			t.Fatal("already asked")
		}
	}
	if len(set.recommend(prompt, nil, nil, 1)) != 3 {
		t.Fatal("empty history")
	}
	set.Items = set.Items[:2]
	if set.recommend(prompt, history, nil, 1) != nil {
		t.Fatal("single item should use standard Q&A")
	}
}
