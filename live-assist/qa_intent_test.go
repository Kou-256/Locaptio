package main

import "testing"

func TestInterviewVariants(t *testing.T) {
	set := QuestionSet{Items: []Pair{
		{"当社を志望する理由は何ですか", "motivation"},
		{"あなたの研究内容を教えてください", "research"},
		{"自作装置の測定結果が正しいことをどう確かめますか", "accuracy"},
		{"2020年の高専ロボコンのテーマは何ですか", "first"},
		{"2023年の高専ロボコンのテーマは何ですか", "second"},
		{"2024年の高専ロボコンについて教えてください", "school"},
		{"2024年の学生ロボコンについて教えてください", "university"},
		{"廃炉創造ロボコンについて教えてください", "廃炉の機体は「テストCR」です。"},
	}}
	for input, want := range map[string]string{
		"今取り組んでいる研究について聞かせてください": "research",
		"測定値の信頼性はどう検証しますか":       "accuracy",
		"２０２０年のロボコンについて教えてください":  "first",
		"23年のロボコンはどんな競技でしたか":     "second",
		"2024年のロボコンは何ですか":        "",
		"2024年の高専のロボコンは何ですか":     "school",
		"2024年の大学のロボコンは何ですか":     "university",
		"2025年のロボコンは何ですか":        "",
		"テストシーアールはどんな機体ですか":      "廃炉の機体は「テストCR」です。",
		"研究内容についてはあらかじめご了承ください。": "",
		"廃炉ロボコンは何人で参加しましたか":      "",
		"なぜこの大学を志望したのですか":        "",
	} {
		got, _, _ := set.resolve(Event{English: input})
		if len(got) > 1 || len(got) == 0 && want != "" || len(got) == 1 && got[0].Answer != want {
			t.Errorf("%s: got %v want %s", input, got, want)
		}
	}
}
