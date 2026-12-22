package main

import (
	"regexp"
	"strings"
	"time"
)

var deferredRequest = regexp.MustCompile("(説明|教えて|お聞かせ|お話し|聞かせ|紹介).{0,12}(いただけます|もらえます|ください|でしょうか|願えます|お願い)")
var openTopic = regexp.MustCompile("(について|内容を|テーマを|に関して|経験を|理由を|ところを|研究を|点を)$")
var introduction = regexp.MustCompile("^(紹介をお願いします|.*簡単な自己紹介ですね|自己紹介からお願いします)$")

// Windows can finalize the topic and the question ending under different IDs.
// Use only recent fragments and never duplicate the source transcript in State.
func (set *QuestionSet) spokenQuestion(e Event, previous []Event) string {
	if e.Manual || e.Test || !e.Final {
		return e.English
	}
	text := strings.TrimSpace(e.English)
	normalized := qaNorm(text)
	if introduction.MatchString(normalized) {
		return "自己紹介をお願いします。"
	}
	if announcement.MatchString(text) || len(previous) == 0 {
		return text
	}
	// Prefer an exact reconstruction across an arbitrary split, even inside a word.
	joined := text
	fallback := text
	for i := len(previous) - 1; i >= 0 && i >= len(previous)-5; i-- {
		h := previous[i]
		if h.Id == e.Id || len([]rune(h.English)) > 150 {
			break
		}
		if a, err := time.Parse("15:04:05", e.Time); err == nil {
			if b, err := time.Parse("15:04:05", h.Time); err == nil && (a.Sub(b) > 25*time.Second || a.Before(b)) {
				break
			}
		}
		prefix := strings.TrimRight(strings.TrimSpace(h.English), "。、？！?!")
		if prefix == "" || strings.HasSuffix(h.English, "？") || strings.HasSuffix(h.English, "?") {
			break
		}
		joined = prefix + joined
		combined := qaNorm(joined)
		for _, p := range set.Items {
			if combined == qaNorm(p.Question) {
				return joined
			}
		}
		// Interviewers may insert instructions about their handout before asking
		// the candidate to explain a topic several captions later.
		if fallback == text && deferredRequest.MatchString(normalized) && interviewIntent(normalized) == "" &&
			openTopic.MatchString(qaNorm(prefix)) && interviewIntent(qaNorm(prefix)) != "" {
			fallback = prefix + text
		}
		if i == len(previous)-1 && !isQuestion(h.English) && !completed.MatchString(h.English) &&
			!announcement.MatchString(h.English) && (isQuestion(text) || qaRequest.MatchString(normalized)) &&
			interviewIntent(normalized) == "" && interviewIntent(combined) != "" && !specificFact.MatchString(normalized) &&
			(openTopic.MatchString(qaNorm(prefix)) || splitEnding.MatchString(text) || strings.HasSuffix(h.English, "、")) {
			fallback = joined
		}
	}
	return fallback
}
