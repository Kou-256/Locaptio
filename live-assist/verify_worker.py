"""Exercise the shipped JSONL executable against a loopback-only SSE server."""
import json
import os
import subprocess
import sys
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        assert self.path == "/v1/chat/completions"
        assert self.headers["Authorization"] == "Bearer mock-key"
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        system, data = [m["content"] for m in body["messages"]]
        if "登録回答" in system:
            assert "企業A" in data and "試行回数" in data and "研究メモ" not in data
        else:
            assert "要約" in system and "回答" in system and "研究メモ" in data
        assert "無関連資料" not in data
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        for part in ("試行回数", "30%削減"):
            self.wfile.write(("data: " + json.dumps({"choices": [{"delta": {"content": part}}]}) + "\n\n").encode())
        self.wfile.write(b'data: {"usage":{"prompt_tokens":100,"completion_tokens":10,"prompt_tokens_details":{"cached_tokens":20}}}\n\ndata: [DONE]\n\n')


def run(exe, folder, config, events):
    lines = "".join(json.dumps(item) + "\n" for item in [config, *events])
    output = subprocess.run([exe], input=lines, capture_output=True, encoding="utf8",
                            env=dict(os.environ, LOCALAPPDATA=folder), timeout=10, check=True)
    assert "mock-key" not in output.stdout + output.stderr
    return [json.loads(line) for line in output.stdout.splitlines()]


with tempfile.TemporaryDirectory() as tmp, HTTPServer(("127.0.0.1", 0), Handler) as server:
    threading.Thread(target=server.serve_forever, daemon=True).start()
    config = dict(Version=1, Base="http://127.0.0.1:%d/v1" % server.server_port,
                  Model="mock", Key="mock-key", Modes=["回答", "即時要約"], Stream=True,
                  Docs=[dict(Name="研究メモ", Role="自分の資料", Text="ベイズ最適化で試行回数30%削減"),
                        dict(Name="無関連資料", Text="別件の契約書")],
                  Tokens=500, Timeout=4, InputPrice=1, OutputPrice=2, CachePrice=0.5, Budget=0.0001)
    event = dict(Id=1, Revision=2, Final=True, English="ベイズ最適化の効果を教えてください")
    results = run(sys.argv[1], tmp, config, [dict(event, Final=False), event, event])
    assert [r["Status"] for r in results] == ["推論中", "生成中", "完了"]
    last = results[-1]
    assert last["Text"] == "試行回数30%削減"
    assert last["Usage"]["Requests"] == 1 and last["Usage"]["Month"] == 0.00011
    blocked = run(sys.argv[1], tmp, config, [event])
    assert blocked[-1]["Status"] == "予算上限"
    preview = run(sys.argv[1], tmp, dict(config, PreviewOnly=True), [event])
    assert preview[-1]["Status"] == "プレビュー" and "研究メモ" in preview[-1]["Text"]
    qa = dict(Name="企業A", Items=[dict(Question="ベイズ最適化の効果", Answer="試行回数は30%減。"),
                                   dict(Question="趣味", Answer="無関連資料")])
    cfg = dict(config, Budget=0, QA=qa)
    statement = dict(event, English="今日は研究の背景を説明します。")
    ignored = run(sys.argv[1], tmp, dict(config, Modes=["回答"]), [statement])
    assert ignored[-1]["Status"] == "対象外" and ignored[-1]["Usage"]["Requests"] == 0
    focused = dict(config, Modes=["回答"], Grounded=True, Trigger="question", Base="", Model="local")
    notice = dict(event, English="あらかじめご了承ください。ビデオは常時オフでご参加ください。")
    assert not run(sys.argv[1], tmp, focused, [notice])
    custom = run(sys.argv[1], tmp, dict(focused, SessionInstruction="最初に要点を話す", PreviewOnly=True), [event])
    assert "最初に要点を話す" in custom[-1]["Text"]
    mixed = dict(focused, Docs=[
        dict(Name="募集要項", Role="企業の資料", Text="研究と品質改善で年間500万円削減を目指す"),
        dict(Name="未確認", Role="未分類", Text="研究で特許100件"),
        dict(Name="ES", Role="自分の資料", Text="研究で蛍光体の測定装置を設計しました")])
    work = run(sys.argv[1], tmp, mixed, [dict(event, English="あなたの研究内容を教えてください。")])[-1]["Preview"]
    assert "蛍光体" in work and "500万円" not in work and "100件" not in work
    job = run(sys.argv[1], tmp, mixed, [dict(event, English="入社後の品質改善にどう取り組みたいですか？")])[-1]["Preview"]
    assert "企業の資料" in job and "500万円" in job
    print("PASS: personal evidence excludes recruitment targets and unclassified references")
    general = dict(focused, Grounded=False)
    for docs in [[], config["Docs"]]:
        answer = run(sys.argv[1], tmp, dict(general, Docs=docs), [notice, event])
        assert [r["Status"] for r in answer] == ["推論中", "local"]
        assert "一般知識" in answer[-1]["Text"] and "根拠不足" not in answer[-1]["Text"]
        assert "研究メモ" not in answer[-1]["Preview"] and "30%" not in answer[-1]["Preview"]
    sequence = run(sys.argv[1], tmp, focused, [event, dict(notice, Revision=3)])
    assert [r["Status"] for r in sequence] == ["資料を検索済み", "local", "対象外"]
    assert "30%" in sequence[0]["Evidence"] and "無関連資料" not in sequence[1]["Preview"]
    context_cfg = dict(focused, Contextual=True, History=3, Docs=[dict(Name="研究概要書", Role="自分の資料", Text="ベイズ最適化で試行回数30%削減")])
    topic = dict(event, English="あなたの研究内容を")
    ask = dict(event, Id=2, English="教えてください。")
    for turns in ([dict(topic, English="研究内容を教え。"), dict(ask, English="てください。")],
                  [dict(ask, English="研究内容を。教えてください。")]):
        responses = run(sys.argv[1], tmp, context_cfg, turns)
        assert responses[-1]["Status"] == "local"
        assert responses[-1]["Event"]["English"] == "研究内容を教えてください。"
    repeated = run(sys.argv[1], tmp, context_cfg, [ask, ask, dict(ask, Id=3)])
    assert [r["Event"]["Id"] for r in repeated if r["Status"] == "local"] == [2, 3]
    follow = dict(event, Id=3, English="その研究についてもう少し詳しく。")
    sequence = run(sys.argv[1], tmp, context_cfg, [topic, ask, follow, dict(follow, Inferred=True)])
    answers = [r for r in sequence if r["Status"] == "local"]
    assert answers[0]["Event"]["English"] == "あなたの研究内容を教えてください。"
    assert "その研究" in answers[1]["Preview"] and "ベイズ" in answers[1]["Preview"]
    team = dict(event, Id=33, English="あ聞こえてますか\\\nではあなたが、今までチームで取り組んできた経験をお聞かせください。")
    closing = dict(event, Id=34, English="最後に何か質問はありますか？")
    for turns in ([team], [dict(team, Id=31, English="チームで取り組んだ経験をお聞かせ"), dict(team, English="ください。")]):
        output = run(sys.argv[1], tmp, focused, turns)
        assert output[-1]["Status"] == "local" and "一般知識" in output[-1]["Text"]
        assert "チーム" in output[-1]["Event"]["English"] and "聞こえ" not in output[-1]["Event"]["English"]
    for cfg_reverse in [focused, general]:
        output = run(sys.argv[1], tmp, cfg_reverse, [closing])
        assert "逆質問" in output[-1]["Text"] and "根拠不足" not in output[-1]["Text"]
    direct = run(sys.argv[1], tmp, cfg, [event])
    assert direct[-1]["Text"] == qa["Items"][0]["Answer"] and direct[-1]["Usage"]["Requests"] == 0
    qa["Optimize"] = True
    optimized = run(sys.argv[1], tmp, cfg, [event])
    assert optimized[-1]["Text"] == "試行回数30%削減" and optimized[-1]["Usage"]["Requests"] == 1
    qa.update(Optimize=False, Fallback=True)
    fallback = run(sys.argv[1], tmp, cfg, [dict(event, English="試行回数はどのくらいですか")])
    assert fallback[-1]["Text"] == "試行回数30%削減" and fallback[-1]["Usage"]["Requests"] == 1
    print("PASS: original without HTTP, AI adaptation, fallback and set isolation")
    server.shutdown()
    print("PASS: JSONL, SSE, dedup, retrieval, cached pricing, monthly cap after restart and preview", last["Usage"])
