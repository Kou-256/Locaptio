package main

import (
	"fmt"
	"regexp"
	"sort"
	"strings"
	"unicode"
)

// 「経験はありますか」のような応募者への質問とは区別する。
var invitation = regexp.MustCompile("(逆質問|ご?質問|聞いておきたいこと|聞きたいこと|知りたいこと|確認しておきたいこと|聞いてみたいこと|お聞きになりたいこと|確認したいこと|気になったこと|気になること|気になる点|尋ねたいこと)(は|が|も|などは|など|とか|って)?(何か|なにか)?(あったりします|あります|ございます|あるでしょう|ありますでしょう|ございますでしょう|ありません|ございません)か$|について(何か|なにか)?(聞きたい|聞いておきたい)ですか$|逆質問(をお願いします)?$")
var explained = regexp.MustCompile("弊社|当社|私たち|うちでは|説明しました|を採用して|仕組みです|ようにしています|を設けて")
var followOn = regexp.MustCompile("ほかに|他に|もう一つ|もうひとつ|ほかにも")
var askBack = regexp.MustCompile("ですか|ますか|しょうか|せんか|教えて|伺え|伺い|お聞き|お聞かせ|知りたい|聞きたい|ください|[?？]")
var boilerplate = strings.NewReplacer("御社", "", "弊社", "", "当社", "", "質問", "", "何か", "", "最後", "", "自分", "", "関心", "", "興味", "", "経験", "", "担当", "", "具体的", "", "部分", "", "場合", "", "実際", "", "特に", "", "開発", "", "装置", "", "研究", "")

// Closely related terms need not appear verbatim in the transcript.
var interviewTopics = []*regexp.Regexp{
	regexp.MustCompile("蛍光|積分球|量子収率|粉末|rf[-－ ]?6000|分光光度計"),
	regexp.MustCompile("半導体|電子部品|歩留まり|歩留り|検査|欠陥|[xｘ]線|エックス線"),
	regexp.MustCompile("ロボット|ロボコン|自動化|自律型実験|試料を受け渡す"),
	regexp.MustCompile("回路|制御|機構|ハードウェア|ソフトウェア|プログラム|ノイズ|cad|eda"),
	regexp.MustCompile("共創|共同研究|共同開発|産学連携|社外|産学|kyolabs|innovation plaza"),
}

func reverseTerms(text string) map[string]bool {
	terms := map[string]bool{}
	for i, group := range interviewTopics {
		if group.MatchString(strings.ToLower(text)) {
			terms[fmt.Sprintf("#%d", i)] = true
		}
	}
	var prev rune
	for _, r := range boilerplate.Replace(strings.ToLower(text)) {
		if !unicode.In(r, unicode.Han, unicode.Katakana, unicode.Latin, unicode.Digit) && r != 'ー' {
			prev = 0
			continue
		}
		if prev != 0 {
			terms[string([]rune{prev, r})] = true
		}
		prev = r
	}
	return terms
}

type reverseOption struct {
	pair  Pair
	terms map[string]bool
	score float64
}

// Score only final utterances from this worker. No transcript or ranked list goes to a provider.
func (set *QuestionSet) recommend(prompt string, history []Event, shown map[string]int64, id int64) []Pair {
	if !invitation.MatchString(norm(prompt)) {
		return nil
	}
	var options []reverseOption
	frequency := map[string]int{}
	seen := map[string]bool{}
	for _, p := range set.Items {
		key := norm(p.Answer)
		if seen[key] || !invitation.MatchString(norm(p.Question)) || !askBack.MatchString(p.Answer) {
			continue
		}
		seen[key] = true
		terms := reverseTerms(p.Question + " " + p.Answer)
		for k := range terms {
			frequency[k]++
		}
		options = append(options, reverseOption{pair: p, terms: terms})
	}
	if len(options) < 2 {
		return nil
	}
	// Rare technical terms count more than shared introductions. Cap repeated mentions.
	context := map[string]float64{}
	type utterance struct {
		text      string
		terms     map[string]bool
		explained bool
	}
	var conversation []utterance
	for i, h := range history {
		if invitation.MatchString(norm(h.English)) {
			continue
		}
		weight := 1 + float64(i+1)/float64(len(history))
		terms := reverseTerms(h.English)
		conversation = append(conversation, utterance{norm(h.English), terms, explained.MatchString(h.English) && !isQuestion(h.English)})
		for k := range terms {
			context[k] = min(4, context[k]+weight)
		}
	}
	focus := reverseTerms(prompt)
	for i := range options {
		o := &options[i]
		parts := split.FindAllString(o.pair.Answer, -1)
		if len(parts) == 0 {
			continue
		}
		detail := parts[len(parts)-1]
		target := reverseTerms(detail)
		heading := reverseTerms(o.pair.Question)
		for k := range o.terms {
			points := context[k]
			if focus[k] {
				points += 10
			}
			if strings.HasPrefix(k, "#") {
				points *= 6
			}
			if target[k] || heading[k] {
				points *= 2
			}
			o.score += points / float64(frequency[k])
		}
		// A request for more suggestions should surface unused alternatives.
		if prior, ok := shown[o.pair.Question]; ok && prior != id {
			o.score -= 1000
		}
		if qaNorm(prompt) == qaNorm(o.pair.Question) && !followOn.MatchString(prompt) && len(focus) > 0 {
			// A specific follow-up takes precedence even if it appeared in a previous shortlist.
			o.score += 2000
		}
		// Avoid asking again when the question itself was spoken or the requested detail was explained.
		detailKey := norm(detail)
		for _, h := range conversation {
			if len(detailKey) >= 18 && strings.Contains(h.text, detailKey) {
				o.score -= 500
				break
			}
			if !h.explained {
				continue
			}
			overlap := 0
			for k := range target {
				if h.terms[k] {
					overlap++
				}
			}
			if overlap >= 3 && overlap*2 >= len(target) {
				o.score -= 100
				break
			}
		}
	}
	sort.SliceStable(options, func(i, j int) bool { return options[i].score > options[j].score })
	var result []Pair
	for _, o := range options {
		p := o.pair
		p.Answer = fmt.Sprintf("おすすめ %d\n%s", len(result)+1, p.Answer)
		result = append(result, p)
		if len(result) == 3 {
			break
		}
	}
	return result
}
