# Third-party notices

* Automatic environment bootstrap: [uv 0.13.7](https://github.com/astral-sh/uv/releases/tag/0.13.7), Astral, dual Apache-2.0 / MIT. Downloaded on demand from the official release with a pinned SHA-256; not embedded in Setup. [Licenses](https://github.com/astral-sh/uv/tree/0.13.7).
* Setup executable: built with [Inno Setup](https://jrsoftware.org/isinfo.php), Jordan Russell and Martijn Laan. Inno Setup license: https://github.com/jrsoftware/issrc/blob/main/license.txt.

Locaptio's own code is MIT-licensed. The model weights and optional Python/CUDA/NPU environments are not bundled in this repository or its portable ZIP. Explicit setup downloads them and records revisions/hashes in local manifests. Third-party licenses are separate from Locaptio's MIT license.

モデルは明示的なセットアップで取得します。配布ZIPの `licenses` フォルダーには、ビルドで使用したNuGet依存物・.NET runtime packから取得したLICENSE/NOTICEも含めます。

* STT: [Systran faster-whisper-tiny.en](https://huggingface.co/Systran/faster-whisper-tiny.en), derived from OpenAI Whisper. MIT.
* Multilingual STT: [Systran faster-whisper-small](https://huggingface.co/Systran/faster-whisper-small) and [dropbox-dash faster-whisper-large-v3-turbo](https://huggingface.co/dropbox-dash/faster-whisper-large-v3-turbo), derived from OpenAI Whisper. MIT. CTranslate2 conversion; per-model manifests record source revision and hashes.
* Translation packs (downloaded on request from Settings): [FuguMT ja-en](https://huggingface.co/staka/fugumt-ja-en), Satoshi Takahashi, CC-BY-SA-4.0; [M2M100 418M](https://huggingface.co/facebook/m2m100_418M), Meta AI, MIT. Converted to CTranslate2 int8 on the user's PC; source, revision and hashes are recorded in models/translation-*/manifest.json.
* Local LLM (chosen in Settings, downloaded on request): [Qwen3-1.7B-GGUF](https://huggingface.co/Qwen/Qwen3-1.7B-GGUF) (Q8_0), [Qwen3-4B-GGUF](https://huggingface.co/Qwen/Qwen3-4B-GGUF) (Q4_K_M, default), [Qwen3-8B-GGUF](https://huggingface.co/Qwen/Qwen3-8B-GGUF) and [Qwen3-14B-GGUF](https://huggingface.co/Qwen/Qwen3-14B-GGUF) (Q4_K_M), Qwen, Apache-2.0. Source, revision and SHA-256 are recorded in models/llm/<model>.manifest.json.
* AMD NPU STT: [amd/whisper-small-onnx-npu](https://huggingface.co/amd/whisper-small-onnx-npu), AMD, Apache-2.0 model card; derived from OpenAI Whisper-small. Unmodified downloaded ONNX models and tokenizer are local runtime assets; revision and hashes are recorded by setup_amd_speech.py. AMD's Windows ML execution provider is prepared separately and its supplied third-party notices are preserved with the local compiler copy.
* llama.cpp / llama-cpp-python: https://github.com/ggml-org/llama.cpp and https://github.com/abetlen/llama-cpp-python — MIT.
* Windows App SDK / WinUI: https://github.com/microsoft/WindowsAppSDK — MIT; bundled SDK/runtime license files also apply.
* NVIDIA CUDA / cuDNN: proprietary NVIDIA runtime licenses supplied in the downloaded component directories. Explicit optional setup only; these libraries are external to the MSIX.
* Translation: [FuguMT en-ja](https://huggingface.co/staka/fugumt-en-ja), author staka. [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). モデル重みをCTranslate2形式、INT8に変換した。変換モデルを再配布する際はCC BY-SA 4.0、作者・出典・変更表示を保持する。オリジナルのモデルカードはmodels/fugumt-source/README.md。
* NAudio: https://github.com/naudio/NAudio — MIT.
* [ScreenRecorderLib 7.0.1](https://github.com/sskodje/ScreenRecorderLib), Sverre Skodje — MIT. Screen and window recording to MP4 (Windows Graphics Capture / Desktop Duplication and Media Foundation).
* System.Drawing.Common: https://github.com/dotnet/runtime — MIT. Draws caption images for subtitled video export.
* Microsoft Visual C++ Runtime (msvcp140.dll, vcruntime140.dll, vcruntime140_1.dll, concrt140.dll, vcomp140.dll), Microsoft Corporation — redistributed app-local under the Visual C++ Redistributable license terms, for ScreenRecorderLib and llama.cpp.
* Speaker embeddings: [3D-Speaker / CAMPPlus](https://github.com/modelscope/3D-Speaker), Apache-2.0 project; the optional zh/en common advanced ONNX model is downloaded from the [sherpa-onnx speaker-model release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models). Source URL and SHA256 are recorded in models/speakers/manifest.json. Model weights are not redistributed with Locaptio.
* [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx): Apache-2.0; optional Python/CPU runtime for speaker embedding and VAD. Its ONNX Runtime and dependency notices apply separately.
* [Silero VAD](https://github.com/snakers4/silero-vad): MIT, optional voice activity model downloaded from the sherpa-onnx release; hash recorded in the speaker manifest.
* [NumPy](https://github.com/numpy/numpy): BSD-3-Clause, optional speaker runtime dependency.
* faster-whisper: https://github.com/SYSTRAN/faster-whisper — MIT.
* CTranslate2: https://github.com/OpenNMT/CTranslate2 — MIT.
* Transformers: https://github.com/huggingface/transformers — Apache-2.0.
* SentencePiece: https://github.com/google/sentencepiece — Apache-2.0.
* PyTorch (setup/conversion): https://github.com/pytorch/pytorch — BSD-style.
* huggingface-hub: https://github.com/huggingface/huggingface_hub — Apache-2.0.
* ONNX Runtime / DirectML: https://github.com/microsoft/onnxruntime — MIT; DirectML runtimeのライセンスも同梱物に従う。
* ONNX: https://github.com/onnx/onnx — Apache-2.0.
* Optimum / Optimum ONNX: https://github.com/huggingface/optimum-onnx — Apache-2.0.

これは出典一覧。配布時には各依存物のLICENSE/NOTICEの全文も同梱する。

## Live Assist

- PdfPig 0.1.16, Apache License 2.0. See docs/Apache-2.0.txt and https://github.com/UglyToad/PdfPig.
- The optional locaptio-assist executable includes the Go runtime and standard library. See docs/GO-LICENSE.txt.
