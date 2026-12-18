package main

import (
	"regexp"
	"strings"
)

var followUp = regexp.MustCompile(`^(それ|その|そこ|では|具体的|もう少し|例えば|なぜ|どうして|理由|背景|他に|ほかに)`)
var continuation = regexp.MustCompile(`^(を|について|については|に関して|も|は)?(教えて|説明して|お聞かせ|聞かせて|お願いします|ご説明|お話し|いただけますか|ください)`)
var completed = regexp.MustCompile(`(です|でした|ました|いたします|しています|と考えます|ありがとうございます|よろしくお願いいたします|お願いします)[。！!]*$`)

// 確定字幕が助詞や依頼表現の直前で切れたら、直前の未完の主題を引き継ぐ。
func completeRequest(text string, history []Event) string {
	if len(history) == 0 || !continuation.MatchString(strings.TrimSpace(text)) {
		return text
	}
	prev := strings.TrimSpace(history[len(history)-1].English)
	if len([]rune(prev)) > 100 || completed.MatchString(prev) || isQuestion(prev) || announcement.MatchString(prev) {
		return text
	}
	return strings.TrimRight(prev, "。、 ") + text
}
func recent(history []Event) []string {
	lines := []string{}
	for _, h := range history {
		lines = append(lines, clip(h.English, 100))
	}
	return lines
}
func ambiguous(text string) bool {
	text = strings.TrimSpace(text)
	if announcement.MatchString(text) || len([]rune(norm(text))) < 3 {
		return false
	}
	return followUp.MatchString(text) || !completed.MatchString(text)
}
