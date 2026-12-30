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
readings.update({'长': 'chang', '長': 'chang', '谁': 'shei', '誰': 'shei', '著': 'zhe', '乾': 'gan'})
for phrase, values in sorted(PHRASES_DICT.items()):
    if len(phrase) != len(values) or not all(c in readings for c in phrase):
        continue
    syllables = [to_normal(v[0]) for v in values]
    for key in (phrase, traditional.convert(phrase)):
        if len(key) == len(syllables) and all(c in readings for c in key):
            readings.setdefault(key, ' '.join(syllables))

# Traditional text writes 着 as 著.
for key, value in list(readings.items()):
    if '着' in key:
        readings.setdefault(key.replace('着', '著'), value)

readings.update({'看著': 'kan zhe', '看着': 'kan zhe'})
# Words that read one character unlike its default. Traditional text can write 沉 as 沈.
for char, reading, words in (
    ('著', 'zhu', '著名 著作 著述 著者 著书 著書 著称 著稱 名著 巨著 原著 论著 論著 专著 專著 编著 編著 显著 顯著 昭著 卓著 土著 遗著 遺著 译著 譯著'),
    ('乾', 'qian', '乾坤 乾隆 乾卦'),
    ('沈', 'chen', '沈默 沈重 沈沈 沈醉 沈溺 沈淪 沈睡 沈迷 沈浸 沈沒 沈靜 沈思 沈悶 沈船 沈澱 深沈 低沈 消沈 昏沈 下沈 浮沈 陰沈'),
    ('重', 'chong', '重来 重來'),
    ('着', 'zhao', '睡不着 找不着 用不着 睡得着 找得着'),
    ('著', 'zhao', '睡不著 找不著 用不著 睡得著 找得著'),
):
    for word in words.split():
        readings[word] = ' '.join(reading if c == char else readings[c] for c in word)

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
