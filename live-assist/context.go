package main

import (
	"regexp"
	"strings"
)

var followUp = regexp.MustCompile(`^(それ|その|そこ|では|具体的|もう少し|例えば|なぜ|どうして|理由|背景|他に|ほかに)`)
var continuation = regexp.MustCompile(`^(を|について|については|に関して|も|は)?(おしえて|教えて|説明して|お聞かせ|聞かせて|お願いします|ご説明|お話し|いただけますか|ください)`)
var completed = regexp.MustCompile(`(です|でした|ました|いたします|しています|と考えます|ありがとうございます|よろしくお願いいたします|お願いします)[。！!]*$`)

// 確定字幕が助詞や依頼表現の直前で切れたら、直前の未完の主題を引き継ぐ。
func completeRequest(text string, history []Event) string {
	if len(history) == 0 || !continuation.MatchString(strings.TrimSpace(text)) {
		return text
	}
	prev := cleanInterviewText(history[len(history)-1].English)
	if len([]rune(prev)) > 100 || completed.MatchString(prev) || isQuestion(prev) || announcement.MatchString(prev) {
		return text
	}
	return strings.TrimRight(prev, "。、 ") + text
}
func recent(history []Event) []string {
	lines := []string{}
	for _, h := range history {
		if line := cleanInterviewText(h.English); line != "" && !announcement.MatchString(line) {
			lines = append(lines, clip(line, 100))
		}
	}
	return lines
}
func ambiguous(text string) bool {
	text = cleanInterviewText(text)
	if announcement.MatchString(text) || len([]rune(norm(text))) < 3 {
		return false
	}
	return followUp.MatchString(text) || !completed.MatchString(text)
}

// 字幕の冒頭に通信確認が連結されても後続の面接質問は残す。
var audioLead = regexp.MustCompile(`^[\s　、,。！!？?]*(?:(?:あ+|えーと|もしもし|はい)[、,\s　]*)?(?:(?:私の|こちらの)?(?:声|音声|マイク)(?:の方)?(?:は|が)?[、,\s　]*)?聞こえ(?:てい|て)?ます(?:でしょう)?か[\\、,。！!？?\s　]*`)

// 読点や字幕の空白を挟む依頼も、伝聞と区別するため文末で照合する。
var directRequest = regexp.MustCompile(`(?:教えて|おしえて|説明して|お聞かせ|聞かせて)(?:ください|頂ければ|いただければ|もらっても|いただいても|頂けますか|いただけますか|くれますか|もらえますか)(?:ね|よ|ませんか|ますか|いいですか|と思います|幸いです|でしょうか)?[！!？?]*$`)
var interviewRequest = regexp.MustCompile(`(?:お聞かせ|お話し?|ご説明|ご紹介|お答え|おしえて|聞かせて|教えて|述べて|挙げて|説明して|話して)(?:を)?(?:ください(?:ますか)?|下さい|いただきたい(?:です)?|いただければ(?:と思います|幸いです)?|頂ければと思います|もらえればと思います|願います|ほしい(?:です)?|いただけると(?:嬉しいです|助かります|思います)|お願いします)[ね。、！!？?]*$`)
var interviewTopic = regexp.MustCompile(`(?:経験|取り組み|役割|苦労したこと|工夫した点|自己紹介|志望理由|志望動機|自己PR|自己ＰＲ|ガクチカ|研究内容|研究概要|研究テーマ|強み|弱み|きっかけ|エピソード)(?:を|について|についても|の方を)?(?:簡単に|詳しく|具体的に|一つ|ひとつ)?(?:お願い(?:します|いたします)|聞きたいです|伺いたいです|お聞きしたいです|伺えればと思います)[。！!？?]*$`)
var reverseAsk = regexp.MustCompile(`(?:逆質問|(?:何か|なにか|最後に|弊社に|当社に|こちらに|私に|ご)?(?:ご質問|質問|聞いておきたいこと|聞きたいこと|確認したいこと|気になる点)(?:は|が|などは|等は|など|とか|って)?(?:何か|なにか)?(?:あります|ございます|あるでしょう|ありますでしょう|ございますでしょう|ありません|ございません)か)[。！!？?]*$`)

func isReverseQuestion(text string) bool {
	return reverseAsk.MatchString(compactJapanese.Replace(strings.TrimSpace(text)))
}

func cleanInterviewText(text string) string {
	text = strings.TrimSpace(text)
	return strings.TrimSpace(audioLead.ReplaceAllString(text, ""))
}

var splitEnding = regexp.MustCompile(`^(?:てください|て下さい|ください|下さい|いただけますか|か[。？?]?$|せてください|聞かせください|お願いします)`)
