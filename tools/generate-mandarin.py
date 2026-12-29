"""Regenerate from the repository root with pypinyin==0.55.0 and OpenCC==1.1.9."""
from pathlib import Path
from collections import defaultdict
from opencc import OpenCC
from pypinyin.constants import PINYIN_DICT, PHRASES_DICT
from pypinyin.contrib.tone_convert import to_normal

dest = Path('typebeat.Game.Rulesets.TypeBeat/Resources/mandarin/readings.txt')
traditional = OpenCC('s2t')
readings = {chr(cp): to_normal(values.split(',')[0]) for cp, values in PINYIN_DICT.items()}
# Prefer common standalone readings. Pypinyin's ordering is not a frequency ranking.
readings.update({'长': 'chang', '長': 'chang', '谁': 'shei', '誰': 'shei'})
for phrase, values in sorted(PHRASES_DICT.items()):
    if len(phrase) != len(values) or not all(c in readings for c in phrase):
        continue
    syllables = [to_normal(v[0]) for v in values]
    for key in (phrase, traditional.convert(phrase)):
        if len(key) == len(syllables) and all(c in readings for c in key):
            readings.setdefault(key, ' '.join(syllables))

readings.update({'看著': 'kan zhe', '看着': 'kan zhe'})
# Group single characters by reading; keep contextual phrase overrides separately.
groups = defaultdict(list)
for key, value in readings.items():
    if len(key) == 1:
        groups[value].append(key)
# Keep context corrections and discard phrases that just repeat the defaults.
with dest.open('w', encoding='utf-8', newline='\n') as output:
    for value, chars in sorted(groups.items()):
        output.write(f'{value} {"".join(sorted(chars))}\n')
    for key, value in sorted(readings.items()):
        if len(key) == 1:
            continue
        if key not in ('看著', '看着') and value == ' '.join(readings[c] for c in key):
            continue
        assert all(s.isascii() and s.isalpha() and s.islower() for s in value.split())
        output.write(f'{key} {value}\n')
