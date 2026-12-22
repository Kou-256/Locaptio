package main

import (
	"regexp"
	"strings"
)

// Match the same concept on both sides. Specific follow-ups take precedence
// over broad topics such as research, motivation and teamwork.
type intentRule struct {
	name string
	all  []*regexp.Regexp
}

func intent(name string, patterns ...string) intentRule {
	r := intentRule{name: name}
	for _, p := range patterns {
		r.all = append(r.all, regexp.MustCompile(p))
	}
	return r
}

var interviewRules = []intentRule{
	intent("廃炉比較", "廃炉", "高専|通常|普通", "違い|違います|比較|異な|相違"),
	intent("廃炉", "廃炉", "ロボ|大会|競技|機体"),
	intent("センサー診断", "センサ", "狂|ズレ|ずれ|誤差|異常|切り分け|原因|値が"),
	intent("駆動力不足", "モータ|トルク|駆動力", "足り|不足|出ない|弱い"),
	intent("無線障害", "電波|無線|通信", "混信|干渉|障害|不調|トラブル|途切|切れ"),
	intent("ロボコンの研究応用", "ロボコン", "研究", "生き|生か|活き|活か|役立|つなが|応用|繋が"),
	intent("ロボコンの業務応用", "ロボコン", "会社|当社|入社|仕事|業務|開発|製品", "生き|生か|活き|活か|役立|応用|繋が|活用"),
	intent("ロボコンの苦労", "ロボコン", "苦労|困難|大変|難し|苦戦|苦し|壁|課題"),
	intent("ロボコン経験", "ロボコン", "での経験|の経験|何をし|どんなこと|取り組|活動内容"),
	intent("自己紹介", "自己紹介|経歴を簡単"),
	intent("計測を選んだ理由", "材料|素材", "分析|計測|測定", "なぜ|何故|理由|志望|希望|選"),
	intent("他社比較", "他社|競合|同業|(他|ほか)の.{0,8}メーカー", "魅力|強み|違|比較|比べ|決め手|選|志望"),
	intent("志望動機", "志望動機|志望.{0,5}理由|応募動機|応募理由|なぜ.{0,12}(志望|入社|応募)|なぜ.{0,10}(当社|会社|製作所).{0,6}選|選んだ(のは|理由|決め手)|志望したきっかけ"),
	intent("製品関心", "製品|機器|商品|装置", "気になる|関心|興味|魅力|気になって"),
	intent("配属", "配属|部署", "希望|志望|違|異な"),
	intent("専門性", "専門性|専門分野|機械.{0,8}電気|電気.{0,8}機械", "伸ば|深め|極め|高め|磨|どれ|どの|強化"),
	intent("入社後", "入社|当社|働く|就職", "希望業務|やりたい|やってみたい|携わ|挑戦|どんな仕事|したい|チャレンジ|取り組みたい"),
	intent("非専門向け", "研究|実験", "専門外|専門知識|素人|中学生|小学生|高校生|文系|門外漢|専門でない|専門じゃない"),
	intent("研究の工夫", "研究|実験", "工夫|独創|オリジナ|新規性|独自"),
	intent("装置の自作理由", "装置|測定機|測定器|計測器", "自作|自分で|既製品|市販品", "なぜ|何故|理由|きっかけ|目的|どうして"),
	intent("製品化", "研究用|装置|自作", "製品化|製品に|市販|商品化|実用化"),
	intent("精度と効率", "精度|正確さ", "効率|スピード|速度|高速|時間|速さ"),
	intent("妥当性", "測定|計測|自作|装置", "信頼性|正し|妥当|精度|再現性", "確認|検証|評価|確かめ|担保|保証|示"),
	intent("装置の不具合", "設計|装置|機体", "動か|動作しな|不具合|作動しな|動きが"),
	intent("研究の不調", "研究|実験", "結果が出|結果が得られ|うまくいか|失敗|上手くいか|行き詰|思うよう|想定外"),
	intent("研究概要", "研究内容|研究概要|研究テーマ|研究の内容|どんな研究|どのような研究|研究について|研究を(説明|紹介)|何を研究|研究の概要|研究を.{0,8}(聞かせ|話し|伺|教え)"),
	intent("ガクチカ", "ガクチカ|(学生|大学|高専)(時代|生活).{0,12}(頑張|がんば|力を|注力|打ち込|熱中|取り組|尽力)"),
	intent("検査基準", "(判定|合格|検査)基準.{0,6}(緩|甘|ゆる|下げ)|不良品?.{0,5}(見逃|流出|通し)"),
	intent("歩留まり改善", "歩留|歩どまり|ぶどまり|[0-9]{2,}(パーセント|ぱーせんと)", "上げ|改善|向上|高め|過程|手順|進め方|引き上"),
	intent("歩留まりの定義", "歩留|歩どまり|ぶどまり|[0-9]{2,}(パーセント|ぱーせんと)", "数字|数値|意味|指標|何を|何の|とは|何です"),
	intent("回路ツール", "eda|回路設計.{0,3}(ツール|ソフト)", "導入|採用|変え|切り替|変更|選"),
	intent("引継ぎ", "引き?継ぎ|引き?継い|実務訓練.{0,12}(後|終)|改善.{0,10}(続|定着|維持|残)"),
	intent("個人の役割", "役割|ご自身が担当|自分が担当|あなたが担当|あなた自身の貢献|個人の貢献|担当した部分|担当範囲"),
	intent("チーム経験", "チーム|仲間|周囲|複数人|グループ", "取り組|経験|協力|連携|活動|エピソード|協働|一緒に"),
	intent("動物", "動物", "例え|たとえ|譬え|表す"),
	intent("弱み", "弱み|短所|弱点|伸ばしたい|改善したい点|苦手なところ"),
	intent("強み", "強み|長所|自己pr|アピールポイント|誇れる|得意なこと|負けない(点|こと|ところ|部分)"),
}

func qaNorm(text string) string {
	s := strings.Map(func(c rune) rune {
		if c >= '！' && c <= '～' {
			return c - 0xfee0
		}
		return c
	}, text)
	s = qaWords.Replace(norm(strings.ReplaceAll(s, "%", "パーセント")))
	s = strings.ReplaceAll(s, "質問がありますか", "質問はありますか")
	s = strings.ReplaceAll(s, "ほかの", "他の")
	if contest.MatchString(s) {
		s = shortYear.ReplaceAllString(s, "${1}20${2}年")
	}
	return s
}

var shortYear = regexp.MustCompile("(^|[^0-9])([12][0-9])年")
var unrelatedChoice = regexp.MustCompile("(大学|技大|高専|高校|研究室|学部|学科|専攻|進学先|テーマ|研究対象).{0,6}(選|志望|応募)")
var qaWords = strings.NewReplacer("どうして", "なぜ", "ハーベストデイ", "harvestday", "あおいすいせい", "碧い彗星", "ロボットコンテスト", "ロボコン", "シーアール", "cr", "御社", "当社", "弊社", "当社", "何故", "なぜ", "長岡技術科学大学", "長岡技大")
var qaYear = regexp.MustCompile("20[0-9]{2}年?")
var contest = regexp.MustCompile("ロボコン|競技|大会|ロボット|機体")

// Requests for a specific fact must not silently fall back to a general overview.
var specificFact = regexp.MustCompile("何人|人数|部員数|予算|製作費|制作費|何台|開催地|何キロ|何位|何日|何年生|何時間|何ヶ月")
var employerStrength = regexp.MustCompile("(当社|会社|製品|企業|メーカー)の(強み|弱み|長所|短所)")
var school = regexp.MustCompile("高専|サレジオ")
var university = regexp.MustCompile("学生ロボコン|大学|長岡|技大")
var contestTheme = regexp.MustCompile("洗濯|もぎもぎ|鉄琴|超絶機巧|紙飛行機|フルーツ|田植え|ロボットバスケ|ロボたちの帰還|碧い彗星|harvestday")
var namedRobot = regexp.MustCompile("「([^」]{3,30})」")

func interviewIntent(s string) string {
	if contest.MatchString(s) && !strings.Contains(s, "廃炉") {
		if year := qaYear.FindString(s); year != "" {
			return "大会" + year[:4]
		}
	}
next:
	for _, r := range interviewRules {
		for _, p := range r.all {
			if !p.MatchString(s) {
				continue next
			}
		}
		return r.name
	}
	return ""
}

func (set *QuestionSet) intentRank(text string) ([]candidate, bool) {
	input := qaNorm(text)
	key := interviewIntent(input)
	theme := contestTheme.FindString(input)
	if theme == "田植え" {
		theme = "稲作"
	}
	year := qaYear.FindString(input)
	fact := specificFact.FindString(input)
	differentSubject := unrelatedChoice.MatchString(input) && !strings.Contains(input, "当社")
	if differentSubject || employerStrength.MatchString(input) || fact != "" || (strings.Contains(input, "高専") && !contest.MatchString(input) && year != "") {
		// Leave other sets with a corresponding specific question to the normal ranker.
		for _, p := range set.Items {
			q := qaNorm(p.Question)
			if input == q && q != "" {
				return []candidate{{p, 1}}, true
			}
			if (fact != "" && strings.Contains(q, fact)) || (differentSubject && unrelatedChoice.MatchString(q)) || (employerStrength.MatchString(input) && employerStrength.MatchString(q)) {
				return nil, false
			}
		}
		return nil, true
	}
	var hits []candidate
	for _, p := range set.Items {
		q := qaNorm(p.Question)
		if input == q && q != "" {
			return []candidate{{p, 1}}, true
		}
		if !(contest.MatchString(q) || contest.MatchString(p.Answer)) || invitation.MatchString(q) || (qaYear.FindString(q) == "" && !strings.Contains(q, "廃炉")) {
			continue
		}
		if year != "" && qaYear.FindString(q) != "" && !strings.Contains(q, year[:4]) {
			continue
		}
		if strings.Contains(q, "廃炉") && year != "" && !strings.Contains(input, "廃炉") {
			continue
		}
		if theme != "" && strings.Contains(qaNorm(p.Answer+p.Question), theme) {
			hits = append(hits, candidate{p, .98})
			continue
		}
		for _, m := range namedRobot.FindAllStringSubmatch(p.Answer, -1) {
			if name := qaNorm(m[1]); len([]rune(name)) >= 3 && strings.Contains(input, name) {
				hits = append(hits, candidate{p, .98})
				break
			}
		}
	}
	if len(hits) > 0 {
		return hits, true
	}
	if key == "" {
		return nil, false
	}
	for _, p := range set.Items {
		q := qaNorm(p.Question)
		candidateKey := interviewIntent(q)
		if strings.HasPrefix(key, "大会") && qaYear.MatchString(q) && contest.MatchString(p.Answer) {
			candidateKey = "大会" + qaYear.FindString(q)[:4]
		}
		if invitation.MatchString(q) || candidateKey != key {
			continue
		}
		if strings.HasPrefix(key, "大会") && ((school.MatchString(input) && university.MatchString(q)) || (university.MatchString(input) && school.MatchString(q))) {
			continue
		}
		hits = append(hits, candidate{p, .96})
	}
	return hits, len(hits) > 0 || strings.HasPrefix(key, "大会")
}

var qaRequest = regexp.MustCompile("(ください|下さい|もらえますか|いただけますか|どこでしょう|お願いします|伺えますか|でしょうか|教えて|聞かせて)$")
