"""Run as a separate process because llm_worker disables networking at import."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'inference'))
import llm_worker


class Model:
    def __init__(self, *parts, size=4096):
        self.parts = iter(parts)
        self.calls = []
        self.size = size

    def n_ctx(self):
        return self.size

    def tokenize(self, text, special):
        return list(text)

    def __call__(self, prompt, max_tokens, stream, **kwargs):
        self.calls.append((prompt, max_tokens))
        text, reason = next(self.parts)
        if not stream:
            return {'choices': [{'text': text, 'finish_reason': reason}]}
        return [{'choices': [{'text': text}]}, {'choices': [{'text': '', 'finish_reason': reason}]}]


def run(model, stream=True):
    return llm_worker.assist_completion(model, 'prompt', dict(id=1, stream=stream, limit=512))


if __name__ == '__main__':
    partials = []
    llm_worker.emit = partials.append
    model = Model(('工夫を重ねて', 'length'), ('きました。', 'stop'))
    assert run(model) == ('工夫を重ねてきました。', False)
    assert model.calls == [('prompt', 512), ('prompt工夫を重ねて', 512)]
    assert partials[0]['text'] == '工夫を重ねて'
    assert run(Model(('途中', 'length'), ('まで', 'length'))) == ('途中まで', True)
    assert run(Model(('終了', 'stop'))) == ('終了', False)
    assert run(Model(('一部', 'length')), False) == ('一部', True)
    short = Model(('途中', 'length'), size=16)
    assert run(short) == ('途中', True) and short.calls == [('prompt', 10)]
    assert run(Model(('中断', None))) == ('中断', True)
    print('PASS: continuation, final stop, context and output limits, interrupted stream')
