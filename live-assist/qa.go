package main

import (
	"regexp"
	"sort"
	"strings"
)

// 1セッションに1セットだけ渡す。原文表示では回答本文を加工しない。
type Pair struct{ Question, Answer string }
type QuestionSet struct {
	Name               string
	Items              []Pair
	Optimize, Fallback bool
}
type candidate struct {
	pair  Pair
	score float64
}

var polite = regexp.MustCompile("(は何ですか|はなんですか|について|に関して|を教えて|お聞かせ|お話し|お願いします|ください|頂けますか|いただけますか|でしょうか|ですか|ありますか|あなたの|ご自身の|どんな|どのような|簡単に|具体的に|教えて|聞かせて|くださいませ|お願いし|をして|して|ますか)")
var synonyms = strings.NewReplacer(
	"学生時代に力を入れたこと", "ガクチカ", "学生時代に頑張ったこと", "ガクチカ", "学生時代に最も力を入れたこと", "ガクチカ",
	"志望した理由", "志望動機", "志望する理由", "志望動機", "志望理由", "志望動機", "応募した理由", "志望動機",
	"なぜ弊社を選んだの", "志望動機", "なぜ当社を選んだの", "志望動機", "長所", "強み", "短所", "弱み",
	"自己ｐｒ", "自己pr", "ご経歴", "経歴", "御社", "当社", "弊社", "当社")

func topic(text string) string {
	s := polite.ReplaceAllString(synonyms.Replace(norm(text)), "")
	return strings.Trim(s, "をはのがにでかと")
}
func similarity(a, b string) float64 {
	if a == "" || b == "" {
		return 0
	}
	if a == b {
		return 1
	}
	ga, gb := grams(a), grams(b)
	common := 0
	for k := range ga {
		if gb[k] > 0 {
			common++
		}
	}
	if common == 0 {
		return 0
	}
	score := float64(2*common) / float64(len(ga)+len(gb))
	if len([]rune(b)) >= 2 && strings.Contains(a, b) {
		score = max(score, .78)
	}
	return score
}
func (set *QuestionSet) rank(text string) []candidate {
	hits, handled := set.intentRank(text)
	if handled && (len(hits) > 0 || !set.Fallback) {
		return hits
	}
	// No direct match for this detail. Fallback may still use related context.
	a := topic(text)
	ranked := make([]candidate, 0, len(set.Items))
	for _, item := range set.Items {
		score := similarity(a, topic(item.Question))
		if norm(text) == norm(item.Question) {
			score = 1
		}
		if handled {
			score = min(score, .53)
		}
		if score > 0 {
			ranked = append(ranked, candidate{item, score})
		}
	}
	sort.SliceStable(ranked, func(i, j int) bool { return ranked[i].score > ranked[j].score })
	return ranked
}

// 登録原文、生成用の根拠、生成の要否を分離。無関係な会話はAPIに送らない。
func (set *QuestionSet) resolve(e Event) ([]Pair, []Doc, bool) {
	var exact []Pair
	var docs []Doc
	generate := false
	seen := map[string]bool{}
	for _, part := range split.FindAllString(e.English, -1) {
		if !e.Manual && announcement.MatchString(compactJapanese.Replace(part)) {
			continue
		}
		ranked := set.rank(part)
		match := len(ranked) > 0 && ranked[0].score >= .54
		if match && len(ranked) > 1 && ranked[0].score < 1 && ranked[0].score-ranked[1].score < .07 {
			match = false
		}
		asked := e.Manual || isQuestion(part) || match && (ranked[0].score == 1 || qaRequest.MatchString(norm(part)))
		if !asked {
			continue
		}
		if !match && !set.Fallback {
			continue
		}
		if match && !set.Optimize {
			p := ranked[0].pair
			if !seen[p.Question] {
				exact = append(exact, p)
				seen[p.Question] = true
			}
			continue
		}
		generate = true
		// 未一致時も送信は同一セットの関連候補に限定する。
		if !match && len(ranked) == 0 {
			for _, p := range set.Items {
				if score := similarity(topic(part), topic(p.Answer)); score > 0 {
					ranked = append(ranked, candidate{p, score})
				}
			}
			sort.SliceStable(ranked, func(i, j int) bool { return ranked[i].score > ranked[j].score })
		}
		count := min(3, len(ranked))
		if match {
			count = 1
		}
		for _, hit := range ranked[:count] {
			p := hit.pair
			if len(docs) < 3 && !seen[p.Question] {
				docs = append(docs, Doc{Name: set.Name + " / " + p.Question, Text: clip(p.Answer, 900)})
				seen[p.Question] = true
			}
		}
	}
	return exact, docs, generate
}
