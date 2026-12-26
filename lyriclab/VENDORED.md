# Vendored copy

This folder is a copy of the aligner's own repository, kept in sync with it by hand.

- Upstream repository: https://github.com/Sparpp/typebeat-lyriclab
- Upstream commit: 70b9965 (branch claude/cool-tesla-yaiby3, "Aligner version 12: a full-mix letter
  model is the default engine"), applied on top of this copy's own changes since 1e4d76ee.
- ALIGNER_VERSION: 16

Changes made here and not upstream yet: the mirrored model table (`MODEL_FILES`, models from
dl.typebeat.sh first), version 12's four model files in that table, the install COMPONENTS
(`setup.ps1 -Component`, `setup.sh --component=`, `MODEL_COMPONENTS`: the aligner and Demucs are
installed apart), an aligner run without Demucs reading the full mix instead of failing, and
version 13: a stage that fails on the GPU is run again on the CPU (`on_gpu_or_cpu`), and the CUDA
install uses torch 2.7.1 with CUDA 12.8, which covers the RTX 50 series.

Also here only: the timing model's attention layers run in the cheaper equivalent form the ONNX
Runtime trial found (`attention_by_distance`, no version change: the alignment is the same to the
millisecond), the table lists the two models converted for ONNX Runtime (`ONNX_CONVERSION`), and
version 14: on the processor the timing model runs converted, through ONNX Runtime (`ConvertedLetterNet`,
the `aligner-onnx` model set), the published model is deleted as soon as setup or an update has the converted one in place
(`retire_published_model`), and any failure falls back to the published model in PyTorch. Where
setup could install ONNX Runtime's WebGPU build (`onnxruntime-webgpu==1.27.0` on Windows x64, Apple
Silicon and Linux x64; `onnxruntime==1.27.0` elsewhere), the converted model runs on the graphics card
when the card passes a check on a fixed clip at the start of each run (`card_or_processor`), and on
the processor otherwise or when the card fails mid-run. Demucs likewise, in its own install: setup puts the WebGPU build
alone there on the processor (its converted network is only worth it on a card) and then fetches
that network (the `demucs-onnx` model set), and each separation checks the card against the
published model on a fixed clip (`demucs_on_card`), else runs Demucs on the processor as before.

And version 15: setup installs exact versions checked against their hashes (`packages.lock`,
`torch-cpu.lock` and `torch-cuda.lock`, made from `lock/pyproject.toml`; uv 0.13.13), an update renews
ffmpeg, and `ensure_wav` lets ffmpeg read audio formats only. A sync from upstream that dropped these
would bring back what they fixed.

And version 16: word starts from the start refiner and the boundary head (`place_starts`; the head's
file, `boundary_head_bh1.npz`, is in `MODEL_FILES`), plain lyrics values for the full mix (`W2V_SET`),
18 s windows, 8 bit weights on the processor and half precision downloads for graphics cards
(`PROCESSOR_INT8`, `CONVERTED_WEIGHTS`), the card verdict (`CARD_VERDICT`), the deletion of version 15's
2.3 GB weights where they are no longer read (`retire_shipped_weights`), syllable cuts for Japanese songs
and for songs sung in Cyrillic (`JA_SYLLABLES`, `LANG_SYLLABLES`), English words cut by a pronouncing
dictionary (`SYLLABLE_CUTS`; the notice its licence asks for stands beside its texts and stays there), no
"estimated" mark in timing.json (`MARK_ESTIMATED`), Demucs in the aligner's process, and the switches that
only save time. Each is a constant of `align_lyrics.py` whose old value gives version 15 back.

`ALIGNER_VERSION` above is the value `align_lyrics.py` declares. The game's tests
(`LyricMapImporterTest.VendoredRecordNamesTheShippedAlignerVersion`) check that the two agree,
so a sync that changes the script's version updates this file in the same commit, with the
upstream commit it was taken from.
