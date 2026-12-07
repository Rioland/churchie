#!/usr/bin/env python3
"""
Builds src/Churchie.App/Bibles/yo-atoka.json.gz: Bíbélì Mímọ́ Àtọ̀ka, Bishop Michael Fagun's
Yoruba translation of the Jerusalem Bible (St. Paul Publishers, 1991), with the
deuterocanonical books. Included in Churchie with the permission of its rights holders.

Source: the chapter files of the "Bibeli Mimo Atoka" app (github.com/Rioland/dbbibleapp,
folder assets/pdf): one plain-text file per chapter, e.g. Gen1.txt, Psalm23.txt.

Usage:
  python3 convert_atoka.py <dbbibleapp checkout> <output folder>

How a chapter file looks, and what this script does with it:
  * Lines in CAPITALS are section headings ("ÌṢẸ̀DÁ AYÉ") - left out, like other Bibles in Churchie.
  * A verse starts with its number. The number is often in the middle of a line, sometimes
    without a space ("ró,3 kí"). Verse 1 often has no number at all.
  * The chapter number may stand alone on a line, or in front of verse 1.
  * Psalms carry the old Greek/Latin psalm number in brackets ("(22)") - left out.
  * A few places have parts of verses numbered like "1(3)" (the Greek additions to Esther,
    2 Chronicles 5:11-13). Those parts are kept inside their verse, each as its own paragraph,
    so Churchie shows them on separate slides.
  * Daniel 3:24(1)-24(67), the prayer of Azariah and the song of the three young men, become
    Daniel 3:24-90 and the verses after them 3:91-97 - the usual Catholic numbering (and the
    Jerusalem Bible's own).
  * The foreword ("prologue") of Ecclesiasticus is left out: Churchie has nowhere to put it.

The source files have a number of slips (verse numbers mistyped or left out, a few passages
pasted into the wrong chapter, some text in an old Yoruba font). Each one found is fixed by a
rule below (OLD_FONT, TYPOS, FIXES, MOVES, WRONG_FILES), with a comment saying what it fixes.
The script stops with a message if a chapter has a verse missing in the middle, or a fix no
longer matches, so mistakes can't slip through unnoticed. Gaps that are really in the source
(or left out of the Jerusalem Bible on purpose) are listed in KNOWN_GAPS.

Books use Churchie's numbers: 1-66 as usual; the deuterocanonical books use the numbers of the
Zefania Bible format (67 Judith, 68 Wisdom, 69 Tobit, 70 Sirach, 71 Baruch, 72-73 1-2 Maccabees),
in the order of a Catholic Bible.
"""
import gzip
import json
import os
import re
import sys
import unicodedata

# (file name start, Churchie book number, name as printed in the Àtọ̀ka app)
BOOKS = [
    ("Gen", 1, "Gẹ́nẹ́sísì"), ("Exo", 2, "Ẹ́ksódù"), ("Lev", 3, "Léfítíkù"), ("Num", 4, "Nọ́mbà"),
    ("Deut", 5, "Déútẹ́rónómì"), ("Josh", 6, "Jóṣúà"), ("Judge", 7, "Àwọn Adájọ́"), ("Ruth", 8, "Rútù"),
    ("1Sam", 9, "1 Sámúẹ́lì"), ("2Sam", 10, "2 Sámúẹ́lì"), ("1King", 11, "1 Àwọn Ọba"), ("2King", 12, "2 Àwọn Ọba"),
    ("1Chron", 13, "1 Króníkù"), ("2Chron", 14, "2 Króníkù"), ("Ezra", 15, "Ẹ́srà"), ("Neh", 16, "Néhémíà"),
    ("Tobit", 69, "Tóbíásì"), ("Judith", 67, "Júdítì"), ("Esth", 17, "Ẹ́stà"),
    ("1Macca", 72, "1 Makabéè"), ("2Macca", 73, "2 Makabéè"), ("Job", 18, "Jóbù"), ("Psalm", 19, "Àwọn Psálmù"),
    ("Proverb", 20, "Àwọn Òwe"), ("Ecclesiastes", 21, "Eklesiástẹ́sì (Oníwàásù)"),
    ("sos", 22, "Àṣàyàn Orin Sólómọ́nì"), ("Wisdom", 68, "Ìwé Ọgbọ́n"), ("Ecclesiasticus", 70, "Eklesiástíkù (Sírà)"),
    ("Isaiah", 23, "Ìsáíà"), ("Jeremiah", 24, "Jeremíà"), ("Lamentation", 25, "Orin Arò"), ("Baruch", 71, "Bárúkù"),
    ("Ezekiel", 26, "Èsíkíẹ́lì"), ("Daniel", 27, "Dáníẹ́lì"), ("hosea", 28, "Hòséà"), ("Joel", 29, "Jóẹ́lì"),
    ("Amos", 30, "Ámósì"), ("Obadiah", 31, "Ọbadíà"), ("Jonah", 32, "Jónà"), ("Micah", 33, "Míkà"),
    ("Nahum", 34, "Náhúmù"), ("habukkuk", 35, "Hábákúkù"), ("Zephaniah", 36, "Sefanáíà"), ("Haggai", 37, "Hágáì"),
    ("Zechariah", 38, "Sekaríà"), ("Malachi", 39, "Málákì"),
    ("MT", 40, "Mátíù"), ("MAK", 41, "Márkù"), ("LK", 42, "Lúkù"), ("JOHN", 43, "Jòhánù"),
    ("Act", 44, "Ìṣe Àwọn Àpóstélì"), ("Rom", 45, "Rómà"), ("1Kor", 46, "1 Kọ́ríntì"), ("2Kor", 47, "2 Kọ́ríntì"),
    ("Gal", 48, "Gálátíà"), ("Efe", 49, "Éfésù"), ("Fili", 50, "Fílípì"), ("Kol", 51, "Kólósè"),
    ("1Tess", 52, "1 Tẹsalóníkà"), ("2Tess", 53, "2 Tẹsalóníkà"), ("1Tim", 54, "1 Tímótì"), ("2Tim", 55, "2 Tímótì"),
    ("Tit", 56, "Títúsì"), ("Phi", 57, "Fílémọ́nì"), ("Heb", 58, "Hébérù"), ("Jak", 59, "Jákọ́bù"),
    ("1Pet", 60, "1 Pétérù"), ("2Pet", 61, "2 Pétérù"), ("1Joh", 62, "1 Jòhánù"), ("2Joh", 63, "2 Jòhánù"),
    ("3Joh", 64, "3 Jòhánù"), ("Judu", 65, "Júdù"), ("Ifihan", 66, "Ìfihàn (Ìwé Ìran)"),
]

COPYRIGHT = (
    "Bíbélì Mímọ́ Àtọ̀ka © Most Rev. Michael Olatunji Fagun, Bishop Emeritus of Ekiti. "
    "Authorized Yoruba translation of the Jerusalem Bible (Les Éditions du Cerf, Paris), "
    "published by St. Paul Publishers (Pauline Press) since 1991. Used in Churchie with permission."
)

# Verses that are missing from the source files themselves (checked by hand). The script
# refuses to build if any other verse is missing, so a typo can't hide a verse.
KNOWN_GAPS = {
    # Verses the Jerusalem Bible leaves out because the oldest manuscripts don't have them
    **{("Ecclesiasticus", c, v): "not in the Jerusalem Bible" for c, v in [
        (3, 19), (16, 15), (16, 16), (17, 5), (17, 9), (17, 16), (17, 18), (17, 21), (19, 18), (19, 19),
        (19, 21), (22, 7), (22, 8), (24, 18), (24, 24), (25, 12)] + [(26, v) for v in range(19, 28)]},
    ("MAK", 9, 44): "not in the Jerusalem Bible", ("MAK", 9, 46): "not in the Jerusalem Bible",
    # Verses printed elsewhere in the Jerusalem Bible (Job 24:18-24 are moved to chapter 27)
    **{("Job", 24, v): "moved elsewhere in the Jerusalem Bible" for v in range(18, 25)},
    # Missing from the source files themselves
    ("Deut", 27, 15): "missing from the source", ("Judge", 17, 1): "missing from the source",
    **{("2Sam", 20, v): "missing from the source" for v in (11, 12, 13)},
    ("2King", 11, 6): "missing from the source", ("1Chron", 6, 54): "missing from the source",
    ("Esth", 9, 29): "missing from the source", ("Ecclesiasticus", 2, 16): "missing from the source",
    **{("Isaiah", 9, v): "missing from the source" for v in range(5, 17)},
    ("MAK", 16, 8): "missing from the source", ("Heb", 4, 3): "missing from the source",
    ("Heb", 4, 4): "missing from the source",
    # In the source but run into the verse before, with no way to tell where it starts
    ("Josh", 12, 14): "inside 12:13", ("Ecclesiastes", 8, 9): "inside 8:8",
}

# Verse numbers that are mistyped or missing in the source, fixed before reading.
# (chapter file, what to look for (a regular expression), what to put instead)
FIXES = [
    # mistyped numbers
    ("Num21", r"(?m)^13 (?=pẹ̀lú ìdàgẹ̀ẹ̀rẹ̀)", "15 "),
    ("Deut28", r" 4\n2 (?=Kòkòrò)", "\n42 "),
    ("Jeremiah32", r" 1\n3 (?=Níwájú wọn)", "\n13 "),
    ("Ezekiel40", r"(?m)^-43 ", "43 "),
    ("Job31", r"(?m)^623 ", "23 "),
    ("Proverb2", r"(?m)^2 (?=Láti mú ọ yagò)", "12 "),
    ("Psalm37", r"kalẹIdà", "kalẹ\n15 Idà"),
    # Esther 9:19 and 10:3 and Micah 5:4-5: parts typed "192", "31", "41" instead of "19(2)", "3(1)", "4(1)"
    ("Esth9", r"(?m)^19([12])(?=\s)", r"19(\1)"),
    ("Esth10", r"(?m)^\s*3(1[01]|[1-9])(?=\s|[^\d\s])", r"3(\1) "),
    ("Esth10", r"(?m)^11 (?=Ní ọdún kẹ́rìn)", "3(11) "),
    ("Micah5", r"(?m)^([45]|12)([12]) ", r"\1(\2) "),
    ("Zechariah4", r"(?<!\d)(6|10)([12]) ", r"\1(\2) "),
    # ...the Jerusalem Bible prints 4:6b-10a after 4:14; put them back in number order
    ("Zechariah4", r"(?s)(10\(2\) .*?)(\n6\(2\) .*)$", r"\2\n\1"),
    # pieces of other chapters pasted into a file by mistake (each is also in its own chapter)
    ("1Chron24", r"(?s)\n43 Hílénì pẹ̀lú pápá ìjẹ rẹ̀.*$", ""),                      # 1 Chronicles 6:43-66
    ("Num33", r"(?s)\n31 Àwọn ọmọ Gádì àti àwọn ọmọ Rúbẹ́nì fèsì.*?(?=\n34 )", ""),     # Numbers 32:31-33
    ("Ezekiel12", r"(?s) èmi yóò takò yín, àfọ̀ṣẹ Olúwa Yáhwè\..*?(?=\n23 Ó dára! Lọ sọ fún wọn)", ""),  # Ezekiel 13:8-23
    ("Isaiah60", r"(?s)\nIṢẸ WÒLÍÌ\n.*$", ""),                                           # Isaiah 60:14-22 again
    ("Jeremiah8", r"(?s)\nÌWÀ ÌBÀJẸ JÚDÀ\n.*$", ""),                                       # Jeremiah 8:13-23 again
    # the Jerusalem Bible prints Isaiah 38:21-22 after 38:6; put them back at the end
    ("Isaiah38", r"(?s)(\s21 Ìsáyà wí pé.*?)(\n7 .*)$", r"\2\n\1"),
    # more parts of verses typed without brackets
    ("2Sam13", r"(?<!\d)37([12]) ", r"37(\1) "),
    ("1King7", r" 191 ", " 19(1) "),
    ("Esth4", r" 82(?=Gbàdurà)", " 8(2) "),
    ("Job31", r"(?m)^402 ", "40(2) "),
    ("Proverb8", r"(?m)^32([12]) ", r"32(\1) "),
    # words typed twice
    ("Num10", r"(24 aṣíwájú ẹgbẹ́ ẹ̀yà àwọn ọmọ Bẹ́njámẹ́nì ni Abídánì ọmọ Gídéónì\.) àwọn ọmọ Mánásè ni Gàmálíẹ́lì ọmọ Pedasúrì;\s*\n24 aṣíwájú ẹgbẹ́ ẹ̀yà àwọn ọmọ Bẹ́njámẹ́nì ni Abídánì ọmọ Gídéónì\.", r"\1"),
    ("Judge8", r"(tí a lè fi wé tiyín\?) 2 Ó dá wọn lóhùn pé:", r"\1"),
    ("1Macca1", r"14 14 14 ", "14 "),
    ("2Macca7", r"14 Bí ó ti dé ojú ikú ni ó 14 ", "14 "),
    ("Esth1", r"2 Nígbà tí\s+2 Nígbà tí ó", "2 Nígbà tí ó"),
    ("MT27", r"(?<=júwe fún mi\.)\s*\n10 wọ́n sì fi í ra ilẹ̀ amọ̀kòkò, gẹ́gẹ́ bí Olúwa ti[^\n]*", ""),
    ("Rom2", r"8 8 ṣùgbọ́n", "8 ṣùgbọ́n"),
    ("JOHN3", r"(Ẹni kan wà láàárín àwọn Farisé[^\n]*\n)\s*Ẹni kan wà láàárín àwọn Farisé[^\n]*", r"\1"),  # old-font copy
    ("Tit2", r"gbọ́dọ̀ 2:4 jẹ́", "gbọ́dọ̀ jẹ́"),
    ("Job36", r"(?m)^32 (?=Ààrá rẹ̀ kígbe)", "33 "),
    ("Gal4", r"Galatians 4\s*", ""),
    ("2Tess2", r" 2nù", " nù"),
    ("Daniel1", r" 1369(?=\s)", ""),
    ("Daniel13", r" 1393(?=\s)", ""),
    ("hosea6", r"(?<!\d)52 (?=Ìdájọ́ rẹ̀)", "5(2) "),
    ("Zechariah3", r"(?<!\d)42 (?=Áńgẹ́lì Yáhwè)", "4(2) "),
    ("Zechariah3", r"(?<!\d)91 (?=Nítorí wo òkúta)", "9(1) "),
    ("Judge17", r"(?<!\d)([23])([123]) (?=\D)", r"\1(\2) "),
    ("Job24", r"(?m)^16([12]) ", r"16(\1) "),
    ("Daniel10", r"(?<!\d)(20|21)([12]) ", r"\1(\2) "),
    # verse numbers left out: the verse is there, run into the one before it
    ("Ezra3", r"(?=A tún pẹpẹ náà ṣe)", "3 "),
    ("Neh7", r"(?=Bẹ́ẹ̀ ni Ọlọ́run mi ṣí mi lọ́kàn)", "5 "),
    ("Ezekiel4", r"(?=Kí ìwọ́ wọn oúnjẹ tí ìwọ máa jẹ)", "10 "),
    ("Ezekiel29", r"(?=Ní ọjọ́ kínní oṣù kínní ọdún kẹ́tàdínlógbọ̀n)", "17 "),
    ("Ezekiel32", r"(?=Èmi yóò fi ẹ̀jẹ̀ tí ń ṣàn)", "6 "),
    ("Daniel14", r"(?=Ó sì ṣe, ère kan tí a ń pè ní Bélì)", "3 "),
    ("Daniel14", r"(?=Ó wí fún un pé: Wo ilẹ̀)", "19 "),
    ("Zechariah9", r"(?=Týrì ti kọ́ ilé olódi)", "3 "),
    ("MT8", r"(?=Wọ́n sì jáde lọ sínú ẹlẹ́dẹ̀ náà)", "32 "),
    ("MT13", r"(?=Bẹ́ẹ̀ ni àfọ̀ṣẹ wòlíì ti ṣọ)", "35 "),
    ("LK2", r"(?=Bàbá áti ìyá rẹ̀ kún fún àgbàyanu)", "33 "),
    ("Act5", r"(?=Nígbà náà ni ẹ̀rù ńlá ba gbogbo ìjọ)", "11 "),
    ("Act21", r"(?=Ọ̀rọ̀ yìí mú kí àwa)", "12 "),
    ("Exo2", r"(?=Ọlọ́run rí àwọn ọmọ Ísráẹ́lì, ó sí kíyèsí)", "25 "),
    ("Exo30", r"(?=Ẹni-kẹ́ni tí ó bá ṣe ohun olóòórùn dídùn tí ó jọ bẹ́ẹ̀)", "38 "),
    ("Num12", r"(?=Lẹ́yìn náà ni wọ́n tó kúrò ní Kaserótì)", "16 "),
    ("2Chron4", r"(?=àbáwọlé tẹ́mpélì, àwọn ilẹ̀kùn inú)", "22 "),
    ("2Chron16", r"(?=A tẹ́ ẹ lórí àkéte kan)", "14 "),
    ("2Chron33", r"(?=Ṣùgbọ́n àwọn ará ilẹ̀ náà lu gbogbo àwọn ọlọ̀tẹ̀)", "25 "),
]

# Chapter files that hold the wrong text: these chapters are left empty rather than show it.
WRONG_FILES = {
    ("Job", 21): "Job21.txt is a second copy of Job22.txt",
}

# Text that is in the wrong chapter file, moved to the right one before reading:
# (book, from chapter, text to move (regular expression), to chapter, put it before this (or at the start))
MOVES = [
    # Daniel 11:1 and the start of 11:2 are printed at the end of chapter 10
    ("Daniel", 10, r"Aláfẹ̀yìntì mi, tó wá ràn mí lọ́wọ́[\s\S]*$", 11, None, "1 "),
    # Baruch 1:9-19 were typed into chapter 2, in the middle of 2:24
    ("Baruch", 2, r"\n9 Nígbà tí Nebukadinésárì ọba Bábýlónì kó Jékóníà[\s\S]*?(?=\n25 Sì wò ó)", 1, r"\n20 Nítorí náà ni ibi", ""),
]


def nfc(text):
    return unicodedata.normalize("NFC", text)


# A few passages were typed with an old Yoruba font that put Yoruba letters on other
# characters (æ for ọ, ¿ for ẹ́ ...). They are turned back into the real letters.
OLD_FONT = {
    "æ": "ọ", "Æ": "ẹ̀", "ñ": "ọ́", "Ñ": "Ẹ", "ð": "ọ̀", "þ": "ṣ", "¿": "ẹ́", "Å": "ẹ",
    "Ï": "Ẹ̀", "ç": "Ọ", "Ç": "Ọ̀", "Ë": "Ọ́", "∆": "ọ", "∂": "d", "\uf020": " ", "\u2011": "-",
}

# Single slips of the keyboard (checked by reading the verse around each one).
TYPOS = [
    ("å\u0300", "à"), ("å", "à"), ("naa˚", "náà"), ("bọ˚", "bọ́"), ("ẹ˚yin", "ẹ̀yin"), ("dùbúlẹ˚", "dùbúlẹ̀"),
    ("olùṣọ́´", "olùṣọ́"), ("ṣe e´", "ṣe é"), ("pé¨", "pé"), ("olóöyè", "olóyè"), ("fün", "fún"),
    ("aláìlóbiî́", "aláìlóbí"), ("Léfī", "Léfì"), ("ǻ", "á"), ("ẁ", "w"), ("Bệẹ̀", "Bẹ́ẹ̀"), ("Áńǵ́lì", "Áńgẹ́lì"),
]


def repair(text):
    """Undoes the old font, the slips above, and the "e̩" way of typing ẹ."""
    text = nfc(text)
    for wrong, right in OLD_FONT.items():
        text = text.replace(wrong, right)
    for wrong, right in TYPOS:
        text = text.replace(nfc(wrong), nfc(right))
    # COMBINING VERTICAL LINE BELOW is sometimes used instead of the dot below (e̩ for ẹ)
    text = unicodedata.normalize("NFD", text).replace("\u0329", "\u0323")
    return nfc(text)


def is_heading(text):
    """A line written in capitals, like "ÌṢẸ̀DÁ AYÉ" or "PÁÚLÙ KÍ WỌN" (allowing the odd
    small letter typed by mistake, as in "ỌlỌ́RUN")."""
    letters = [ch for ch in text if ch.isalpha()]
    if len(letters) < 2:
        return False
    capitals = sum(ch.isupper() for ch in letters)
    return capitals == len(letters) or (len(letters) >= 8 and capitals >= 0.85 * len(letters))


def strip_heading_at_end(text):
    """Removes a heading that runs onto the end of a verse: capital words at the very end,
    perhaps numbered ("2. SMÝRNÀ") or followed by dates in brackets ("(781-740 BC)")."""
    words = text.split()
    cut = len(words)
    letters = capitals_words = 0
    while cut > 0:
        word = words[cut - 1]
        bare = word.strip(".,;:!?()[]-–")
        if re.fullmatch(r"\(?[\d\-–]+\)?|BC\)?|\d+\.", word) or not bare:
            cut -= 1
            continue
        if any(ch.isalpha() for ch in bare) and all(ch.isupper() for ch in bare if ch.isalpha()):
            letters += sum(ch.isalpha() for ch in bare)
            capitals_words += 1
            cut -= 1
            continue
        break
    numbered = cut < len(words) and re.fullmatch(r"\d+\.", words[cut]) is not None
    # Only after the end of a sentence, so an inscription quoted at the end of a verse
    # ("...lé e lórí: ÈYÍ NI JÉSÙ ỌBA ÀWỌN JÚÙ") stays, and never the whole verse (Daniel 9:24).
    after_sentence = cut > 0 and re.search(r"[.!?”’)]$", words[cut - 1]) is not None
    looks_like_heading = (capitals_words >= 2 and letters >= 10) or (numbered and letters >= 4)
    if looks_like_heading and after_sentence and not words[-1].endswith("."):
        return " ".join(words[:cut])
    return text


def tidy(text):
    text = re.sub(r"[­​]", "", text)        # soft hyphens, zero-width spaces
    text = re.sub(r"\s+", " ", text).strip()
    text = re.sub(r"\s+([,.;:!?])", r"\1", text)       # "ilẹ̀ ." -> "ilẹ̀."
    text = re.sub(r"\s*\($", "", text)                  # a "(" that opens the next verse
    return text


def read_chapter(text, stem, chapter):
    """Returns ({verse: text}, {verse: {part: text}}) for the text of one chapter file."""
    for name, pattern, replacement in FIXES:
        if name == f"{stem}{chapter}":
            text, count = re.subn(nfc(pattern), replacement, text)
            if count == 0:
                sys.exit(f"{name}: the fix {pattern!r} no longer matches the source - check it")

    # 1. Drop headings and the bare chapter number; keep the rest as one stream of text.
    kept = []
    for raw in text.splitlines():
        line = raw.strip()
        if not line:
            continue
        if line == str(chapter) or re.fullmatch(rf"\(?{chapter}\)?\s*\(\d+\)", line):
            continue
        # "1 KỌ́RÍNTÌ" or "2  ÌWÉ KEJÌ ..." at the top: a number followed by a heading
        m = re.match(r"^\d+\s*(.*)$", line)
        if (is_heading(line) and not m) or (m and not kept and m[1] and is_heading(m[1])):
            continue
        kept.append(line)
    stream = "\n".join(kept)

    # 2. Find the verse numbers one after another. A number counts as a verse number when it is
    #    the next one expected (or skips one or two), stands at the start of a line or after a
    #    space or punctuation, and is followed by text.
    verses, parts = {}, {}
    position, expected, current = 0, 1, None
    part_pattern = re.compile(r"(?:(?<=^)|(?<=[\s.,;:!?”“\"'’‘)]))(\d+)\((\d+)\)\s*", re.M)

    def verse_pattern(n):
        # followed by text, by "(" and text (a verse in brackets), or by an old psalm number "(22)"
        return re.compile(rf"(?:(?<=^)|(?<=[\s.,;:!?”“\"'’‘()\]]))({n})(?![.,]\d)(?=\s*(?:[^\d\s()]|\((?!\d)|\(\d+\)\s*[^\d\s]))", re.M)

    def add(key, text):
        if isinstance(key, tuple):
            n, k = key
            parts.setdefault(n, {})
            parts[n][k] = (parts[n].get(k, "") + " " + text).strip()
        else:
            verses[key] = (verses.get(key, "") + " " + text).strip()

    # The chapter number in front of verse 1 ("13 Ọkùnrin kan ...") counts as verse 1.
    first = re.match(rf"^{chapter}(?=\s+[^\d\s(])", stream) if chapter != 1 else None
    if first:
        position, current, expected = first.end(), 1, 2

    # Verses the Jerusalem Bible prints out of order (Judges 20:23 before 20:22) are skipped
    # at first and picked up when they turn up a little later.
    pending = set()

    while True:
        candidates = []
        # The next verse, or one or two further on if the source skips or reorders a verse.
        for jump in range(3):
            m = verse_pattern(expected + jump).search(stream, position)
            if m:
                candidates.append((m.start(), "verse", expected + jump, m))
        if not candidates:
            # A longer stretch of verses is missing from the source (2 Samuel 20:11-13):
            # accept a number further on, but only at the start of a line.
            for n in range(expected + 3, expected + 30):
                m = re.compile(rf"(?m)^{n}(?=\s+[^\d\s])").search(stream, position)
                if m:
                    candidates.append((m.start(), "verse", n, m))
                    break
        for n in pending:
            # a verse skipped further back must start a line, so stray numbers aren't taken
            pattern = verse_pattern(n) if expected - n <= 4 else re.compile(rf"(?m)^{n}(?=\s+[^\d\s])")
            m = pattern.search(stream, position)
            if m:
                candidates.append((m.start(), "late", n, m))
        p = part_pattern.search(stream, position)
        if p:
            candidates.append((p.start(), "part", None, p))
        # Parts typed without brackets at the start of a line: "371 ..." for 37(1), "61" for 6(1)
        if 2 <= expected <= 99:
            q = re.compile(rf"(?m)^({expected})([1-9])(?=\s+[^\d\s])").search(stream, position)
            if q:
                candidates.append((q.start(), "part", None, q))
        # A verse number in brackets in the text: "(7) àti apá méjì ..."
        r = re.compile(rf"\(({expected})\)\s*(?=[^\d\s(])").search(stream, position)
        if r and expected > 1:
            candidates.append((r.start(), "verse", expected, r))
        if not candidates:
            break
        start, kind, number, m = min(candidates, key=lambda c: (c[0], c[2] or 0))
        chunk = stream[position:start]
        if chunk.strip():
            add(current if current is not None else 1, chunk)
        if kind == "part":
            # parts that come before their verse (Esther 1:1) still belong to that verse
            current = (int(m[1]), int(m[2]))
        elif kind == "late":
            current = number
            pending.discard(number)
        else:
            pending.update(range(expected, number))
            current = number
            expected = number + 1
        position = m.end()
    tail = stream[position:]
    if tail.strip():
        add(current if current is not None else 1, tail)

    # 3. Clean up: the old Greek/Latin psalm number "(22)" at the start of a verse; the chapter
    #    number left inside verse 1 ("Orin Dáfídì 138 Mo fi...", "211 Nígbà náà" for 21:1);
    #    headings run onto the end of a verse ("... ÌJỌBA ÙSÍÀ NÍ JÚDÀ (781-740 BC)").
    for key in list(verses):
        text = re.sub(r"^\(\d+\)\s*", "", verses[key])
        if key == 1 and chapter >= 2:
            text = re.sub(rf"^{chapter}1\s+(?=[^\d\s])", "", text)
            text = re.sub(rf"(^|\s){chapter}\s+(?=[^\d\s(])", r"\1", text, count=1)
        text = strip_heading_at_end(text)
        if stem == "Psalm" and key <= 3:
            # the old Greek/Latin psalm number after the title: "Orin Dáfídì. (22) Yáhwè ni ..."
            text = re.sub(r"\s*\((\d{1,3})\)\s*",
                          lambda m: " " if abs(int(m[1]) - chapter) <= 1 else m.group(0), text, count=1)
        if text.rstrip().endswith(")") and "(" not in text:
            text = "(" + text  # a verse the Jerusalem Bible puts in brackets: "(44 Ẹni tí ...)"
        verses[key] = tidy(text)
    for n in parts:
        for k in parts[n]:
            parts[n][k] = tidy(parts[n][k])
    return verses, parts


def build_chapter(stem, chapter, verses, parts):
    """Turns the verses into a list; parts of verses become paragraphs of their verse."""
    if stem == "Daniel" and chapter == 3:
        # 3:24(1)-24(67) -> 3:24-90, and the Hebrew 3:24-30 -> 3:91-97
        renumbered = {n: t for n, t in verses.items() if n < 24}
        for k, t in parts.pop(24, {}).items():
            renumbered[23 + k] = t
        for n, t in verses.items():
            if n >= 24:
                renumbered[n + 67] = t
        verses = renumbered

    for n, by_part in parts.items():
        paragraphs = []
        if n in verses and verses[n]:
            paragraphs.append(verses[n])
        paragraphs += [f"({k}) {t}" for k, t in sorted(by_part.items())]
        verses[n] = "\n\n".join(paragraphs)

    count = max(verses) if verses else 0
    texts = [verses.get(v, "") for v in range(1, count + 1)]
    return texts


def read_book(folder, files, stem):
    # 1. Read every chapter file of the book.
    texts = []
    while True:
        name = files.get(f"{stem}{len(texts) + 1}.txt".lower())
        if not name:
            break
        with open(os.path.join(folder, name), encoding="utf-8-sig") as f:
            texts.append(repair(f.read()))

    # 2. The foreword of Ecclesiasticus is numbered 1, 2, 3... and then chapter 1 starts again at 1.
    if stem == "Ecclesiasticus":
        lines = texts[0].split("\n")
        ones = [i for i, line in enumerate(lines) if re.match(r"^\s*1\s+\S", line)]
        if len(ones) < 2:
            sys.exit("Ecclesiasticus 1: couldn't find where chapter 1 starts after the foreword")
        texts[0] = "\n".join(lines[ones[1]:])

    # 3. Move text that is in the wrong chapter file.
    for book, source, pattern, target, before, prefix in MOVES:
        if book != stem:
            continue
        m = re.search(nfc(pattern), texts[source - 1])
        if not m:
            sys.exit(f"{stem}{source}: the text to move to chapter {target} wasn't found")
        texts[source - 1] = texts[source - 1][:m.start()] + texts[source - 1][m.end():]
        piece = prefix + m.group(0).strip("\n") + "\n"
        if before is None:
            texts[target - 1] = piece + texts[target - 1]
        else:
            at = re.search(nfc(before), texts[target - 1])
            if not at:
                sys.exit(f"{stem}{target}: couldn't find where to put the text from chapter {source}")
            texts[target - 1] = texts[target - 1][:at.start()] + "\n" + piece + texts[target - 1][at.start():]

    # 4. Read the verses of each chapter.
    chapters = []
    for chapter, text in enumerate(texts, start=1):
        if (stem, chapter) in WRONG_FILES:
            chapters.append([])
            continue
        verses, parts = read_chapter(text, stem, chapter)
        chapters.append(build_chapter(stem, chapter, verses, parts))
    return chapters


def check(stem, name, chapters):
    problems = []
    for c, texts in enumerate(chapters, start=1):
        if not texts and (stem, c) not in WRONG_FILES:
            problems.append(f"{name} {c}: no verses found")
        for v, t in enumerate(texts, start=1):
            if not t and (stem, c, v) not in KNOWN_GAPS:
                problems.append(f"{name} {c}:{v} is missing")
    return problems


def write(out_dir, stem, data):
    raw = json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    path = os.path.join(out_dir, stem + ".json.gz")
    with open(path, "wb") as f, gzip.GzipFile(fileobj=f, mode="wb", compresslevel=9, mtime=0) as gz:
        gz.write(raw)
    return path


def main(checkout, out_dir, report_only=False):
    folder = os.path.join(checkout, "assets", "pdf")
    files = {f.lower(): f for f in os.listdir(folder)}
    books, problems = [], []
    for stem, number, name in BOOKS:
        chapters = read_book(folder, files, stem)
        problems += check(stem, name, chapters)
        books.append({"number": number, "name": nfc(name), "chapters": chapters})
    if problems:
        print(f"{len(problems)} problems:")
        print("\n".join(problems))
        if not report_only:
            sys.exit(1)
    data = {"abbreviation": "ATOKA", "name": "Bíbélì Mímọ́ Àtọ̀ka (Yoruba, Catholic)", "language": "yo",
            "copyright": COPYRIGHT, "books": books}
    if not report_only:
        os.makedirs(out_dir, exist_ok=True)
        print("wrote", write(out_dir, "yo-atoka", data))
    return data


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(args) != 2:
        sys.exit(__doc__)
    main(args[0], args[1], report_only="--report" in sys.argv)
