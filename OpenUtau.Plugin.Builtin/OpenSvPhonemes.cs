using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using OpenUtau.Api;
using OpenUtau.Core.Ustx;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OpenSV.SynthV2;

/// <summary>OpenSV+ PhonemeDictionary 的 C# 移植（load / loadMandarin / loadCmudict / loadJapaneseKana / lookup）。</summary>
public sealed class OpenSvPhonemeDictionary
{
    private readonly List<(string Symbol, string Category)> phonemes = new();
    private readonly HashSet<string> symbols = new();
    private readonly Dictionary<string, string[]> entries = new();
    private readonly Dictionary<string, string> kana = new();
    private bool isMandarin, isJapanese, isEnglish;

    private static readonly string[] KanaFiles =
    {
        "japanese-hira2romaji.txt", "japanese-kata2romaji-dict.txt", "japanese-sute2romaji-dict.txt",
    };

    public int EntryCount => entries.Count;

    private static string? ResourceText(string fileName)
    {
        var assembly = typeof(OpenSvPhonemeDictionary).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(item => item.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
        if (name is null) return null;
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static string[] SplitFields(string line) =>
        line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

    private static string NormalizePinyin(string text)
    {
        var normalized = text.ToLowerInvariant().Replace("u:", "v").Replace('ü', 'v');
        if (normalized.Length > 0 && normalized[^1] >= '1' && normalized[^1] <= '5')
            normalized = normalized[..^1];
        foreach (var c in normalized) if (c < 'a' || c > 'z') return string.Empty;
        return normalized;
    }

    public bool Load(string phonesFile, string dictionaryFile)
    {
        var phonesText = ResourceText(phonesFile) ?? throw new InvalidOperationException("missing " + phonesFile);
        var dictText = ResourceText(dictionaryFile) ?? throw new InvalidOperationException("missing " + dictionaryFile);
        LoadPhoneInventory(phonesText);
        foreach (var line in Lines(dictText))
        {
            var fields = SplitFields(line);
            if (fields.Length == 0) continue;
            if (fields.Length < 2) return false;
            var pronunciation = fields[1..];
            foreach (var p in pronunciation) if (!symbols.Contains(p)) return false;
            if (entries.TryGetValue(fields[0], out var existing))
            {
                if (existing.SequenceEqual(pronunciation)) continue;
                return false;
            }
            entries[fields[0]] = pronunciation;
        }
        return entries.Count > 0;
    }

    private void LoadPhoneInventory(string text)
    {
        foreach (var line in Lines(text))
        {
            var fields = SplitFields(line);
            if (fields.Length == 0) continue;
            if (fields.Length != 2) throw new InvalidOperationException("bad phone inventory line");
            if (!symbols.Add(fields[0])) throw new InvalidOperationException("duplicate phoneme " + fields[0]);
            phonemes.Add((fields[0], fields[1]));
        }
        if (phonemes.Count == 0) throw new InvalidOperationException("empty phone inventory");
    }

    public bool LoadMandarin(string phonesFile, string dictionaryFile, string cedictFile)
    {
        if (!Load(phonesFile, dictionaryFile)) return false;
        var normalized = new Dictionary<string, string[]>();
        foreach (var (key, value) in entries)
        {
            var norm = NormalizePinyin(key);
            var nk = norm.Length == 0 ? key : norm;
            if (normalized.TryGetValue(nk, out var existing))
            {
                if (!existing.SequenceEqual(value)) return false;
                continue;
            }
            normalized[nk] = value;
        }
        entries.Clear();
        foreach (var kv in normalized) entries[kv.Key] = kv.Value;

        var cedict = ResourceText(cedictFile) ?? throw new InvalidOperationException("missing " + cedictFile);
        int supported = 0;
        foreach (var raw in Lines(cedict))
        {
            var content = raw.Trim();
            if (content.Length == 0 || content.StartsWith('#')) continue;
            if (!ParseCedict(content, out var headwords, out var reading)) continue;
            if (reading.Length != 1) continue;
            var pinyin = NormalizePinyin(reading[0]);
            if (pinyin.Length == 0) continue;
            if (!entries.TryGetValue(pinyin, out var phones)) continue;
            foreach (var headword in headwords) entries.TryAdd(headword, phones);
            supported++;
        }
        isMandarin = true;
        return supported > 0;
    }

    private static bool ParseCedict(string line, out string[] headwords, out string[] reading)
    {
        headwords = Array.Empty<string>();
        reading = Array.Empty<string>();
        var open = line.IndexOf('[');
        var close = line.IndexOf(']');
        if (open <= 0 || close <= open || !char.IsWhiteSpace(line[open - 1])) return false;
        headwords = SplitFields(line[..open]);
        if (headwords.Length != 2 || headwords[0].Contains('[') || headwords[0].Contains(']')
            || headwords[1].Contains('[') || headwords[1].Contains(']')) return false;
        var pinyin = line[(open + 1)..close];
        if (pinyin.Contains('[') || pinyin.Contains(']')) return false;
        reading = SplitFields(pinyin);
        if (reading.Length == 0) return false;
        var suffix = line[(close + 1)..];
        var definitions = suffix.Trim();
        if (definitions.Length > 0 && (!char.IsWhiteSpace(suffix[0]) || !definitions.StartsWith('/') || !definitions.EndsWith('/')))
            return false;
        return true;
    }

    public bool LoadCmudict(string phonesFile, string cmudictFile)
    {
        var phonesText = ResourceText(phonesFile) ?? throw new InvalidOperationException("missing " + phonesFile);
        var dictText = ResourceText(cmudictFile) ?? throw new InvalidOperationException("missing " + cmudictFile);
        LoadPhoneInventory(phonesText);
        int parsed = 0;
        foreach (var raw in Lines(dictText))
        {
            var content = raw.Trim();
            if (content.Length == 0 || content.StartsWith(";;;") || content.StartsWith('#')) continue;
            var fields = SplitFields(content);
            if (fields.Length < 2) continue;
            var word = fields[0].ToLowerInvariant();
            if (word.Contains('(')) continue;
            var pronunciation = new List<string>();
            foreach (var field in fields[1..])
            {
                var s = field.ToLowerInvariant().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                if (!symbols.Contains(s))
                {
                    pronunciation.Clear();
                    break;
                }
                pronunciation.Add(s);
            }
            if (pronunciation.Count == 0) continue;
            entries.TryAdd(word, pronunciation.ToArray());
            parsed++;
        }
        isEnglish = true;
        return parsed > 0;
    }

    public bool LoadJapaneseKana()
    {
        foreach (var file in KanaFiles)
        {
            var text = ResourceText(file);
            if (text is null) continue;
            foreach (var line in Lines(text))
            {
                var fields = SplitFields(line);
                if (fields.Length != 2) continue;
                kana.TryAdd(fields[0], fields[1]);
            }
        }
        isJapanese = true;
        return kana.Count > 0;
    }

    private static string ContractSyllable(string syllable, string glide)
    {
        if (syllable == "chi") return glide == "ya" ? "cha" : glide == "yu" ? "chu" : "cho";
        if (syllable == "shi") return glide == "ya" ? "sha" : glide == "yu" ? "shu" : "sho";
        if (syllable.Length > 0 && syllable[^1] == 'i') return syllable[..^1] + glide;
        return syllable + glide;
    }

    public bool Lookup(string lyrics, out string[] output)
    {
        output = Array.Empty<string>();
        if (phonemes.Count == 0 || entries.Count == 0) return false;
        var text = lyrics ?? string.Empty;
        if (text.Length == 0) return false;
        if (isJapanese) return LookupJapanese(text, out output);
        if (isMandarin) return LookupMandarin(text, out output);
        if (text.Any(c => c is ' ' or '\t' or '\r' or '\n')) return false;
        var normalized = isEnglish ? text.ToLowerInvariant() : string.Empty;
        var key = normalized.Length == 0 ? text : normalized;
        if (!entries.TryGetValue(key, out var found)) return false;
        output = found;
        return true;
    }

    private bool LookupMandarin(string text, out string[] output)
    {
        output = Array.Empty<string>();
        var tokens = SplitFields(text);
        if (tokens.Length == 0) return false;
        var result = new List<string>();
        foreach (string token in tokens)
        {
            if (entries.TryGetValue(token, out var direct))
            {
                result.AddRange(direct);
                continue;
            }
            string normalized = NormalizePinyin(token);
            string key = normalized.Length == 0 ? token : normalized;
            if (entries.TryGetValue(key, out var found))
            {
                result.AddRange(found);
                continue;
            }
            if (token.Length > 1 && token.Any(c => c >= '\u3400' && c <= '\u9fff'))
            {
                bool charsOk = true;
                foreach (char c in token)
                {
                    if (!entries.TryGetValue(c.ToString(), out var charPhones))
                    {
                        charsOk = false;
                        break;
                    }
                    result.AddRange(charPhones);
                }
                if (charsOk) continue;
            }
            return false;
        }
        if (result.Count == 0) return false;
        output = result.ToArray();
        return true;
    }

    private bool LookupJapanese(string text, out string[] output)
    {
        output = Array.Empty<string>();
        if (entries.TryGetValue(text, out var direct))
        {
            output = direct;
            return true;
        }
        string Romaji(char c) => kana.TryGetValue(c.ToString(), out var r) ? r : string.Empty;
        var result = new List<string>();
        bool sokuon = false;
        string previous = string.Empty;
        for (int index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is '\u3063' or '\u30c3')
            {
                sokuon = true;
                continue;
            }
            if (character == '\u30fc')
            {
                if (previous.Length == 0 || !"aiueo".Contains(previous[^1])) return false;
                result.Add(previous[^1].ToString());
                sokuon = false;
                continue;
            }
            var syllable = Romaji(character);
            if (syllable.Length == 0) return false;
            if (index + 1 < text.Length)
            {
                var glide = Romaji(text[index + 1]);
                if (glide is "ya" or "yu" or "yo")
                {
                    syllable = ContractSyllable(syllable, glide);
                    index++;
                }
            }
            if (!entries.TryGetValue(syllable, out var pronunciation)) return false;
            if (sokuon)
            {
                result.Add("cl");
                sokuon = false;
            }
            result.AddRange(pronunciation);
            previous = syllable;
        }
        if (sokuon) result.Add("cl");
        if (result.Count == 0) return false;
        output = result.ToArray();
        return true;
    }

    public bool ParseExplicit(string text, out string[] output)
    {
        output = Array.Empty<string>();
        var fields = SplitFields(text ?? string.Empty);
        if (fields.Length == 0) return false;
        foreach (var field in fields) if (!symbols.Contains(field)) return false;
        output = fields;
        return true;
    }
}

/// <summary>OpenSV 音素器的公共基类。</summary>
public abstract class OpenSvPhonemizerBase : Phonemizer
{
    private readonly Dictionary<string, OpenSvPhonemeDictionary> dictionaries = new(StringComparer.Ordinal);
    private readonly object gate = new();

    protected abstract string DefaultLanguage { get; }

    private OpenSvPhonemeDictionary? DictionaryFor(string language)
    {
        lock (gate)
        {
            if (dictionaries.TryGetValue(language, out var dictionary)) return dictionary;
            dictionary = CreateDictionary(language);
            if (dictionary != null) dictionaries[language] = dictionary;
            return dictionary;
        }
    }

    private static OpenSvPhonemeDictionary? CreateDictionary(string language)
    {
        switch (language)
        {
            case "japanese":
                var japanese = new OpenSvPhonemeDictionary();
                japanese.LoadJapaneseKana();
                japanese.Load("japanese-romaji-phones.txt", "japanese-romaji.txt");
                return japanese;
            case "mandarin":
                var mandarin = new OpenSvPhonemeDictionary();
                mandarin.LoadMandarin("mandarin-xsampa-phones.txt", "mandarin-xsampa.txt", "cedict.txt");
                return mandarin;
            case "english":
                var english = new OpenSvPhonemeDictionary();
                english.LoadCmudict("english-arpabet-phones.txt", "cmudict.txt");
                return english;
            default:
                return null;
        }
    }

    public override void SetSinger(USinger singer) { }

    public override Result Process(Note[] notes, Note? prev, Note? next, Note? prevNeighbour,
        Note? nextNeighbour, Note[] prevs)
    {
        var note = notes[0];
        string language = DefaultLanguage;
        string lyric = note.lyric ?? string.Empty;
        bool tagged = OpenUtau.Core.SynthV.SvPhonemes.TryParseTag(
            lyric, out var taggedLanguage, out var taggedBody);
        if (tagged)
        {
            language = taggedLanguage;
            lyric = taggedBody;
        }

        string[] phones;
        if (!string.IsNullOrWhiteSpace(note.phoneticHint))
        {
            string hint = note.phoneticHint;
            if (OpenUtau.Core.SynthV.SvPhonemes.TryParseTag(hint, out var hintLanguage, out var hintBody))
            {
                language = hintLanguage;
                tagged = true;
                hint = hintBody;
            }
            if (!TryExplicit(hint, language, tagged, out phones)) phones = new[] { "pau" };
        }
        else if (!TryLookup(lyric, language, tagged, out phones))
        {
            phones = new[] { "pau" };
        }
        if (phones.Length == 0) phones = new[] { "pau" };
        var result = new Phoneme[phones.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new Phoneme
            {
                phoneme = phones[i],
                position = result.Length == 1 ? 0 : note.duration * i / result.Length,
            };
        }
        return new Result { phonemes = result };
    }

    private bool TryLookup(string text, string language, bool tagged, out string[] phones)
    {
        var dictionary = DictionaryFor(language);
        if (dictionary != null && dictionary.Lookup(text, out phones) && phones.Length > 0) return true;
        phones = Array.Empty<string>();
        if (tagged) return false;
        foreach (string fallback in FallbackLanguages(text, language))
        {
            var alternate = DictionaryFor(fallback);
            if (alternate != null && alternate.Lookup(text, out var result) && result.Length > 0)
            {
                phones = result;
                return true;
            }
        }
        return false;
    }

    private bool TryExplicit(string text, string language, bool tagged, out string[] phones)
    {
        var dictionary = DictionaryFor(language);
        if (dictionary != null && dictionary.ParseExplicit(text, out phones) && phones.Length > 0) return true;
        phones = Array.Empty<string>();
        if (tagged) return false;
        foreach (string fallback in FallbackLanguages(text, language))
        {
            var alternate = DictionaryFor(fallback);
            if (alternate != null && alternate.ParseExplicit(text, out var result) && result.Length > 0)
            {
                phones = result;
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<string> FallbackLanguages(string text, string primary)
    {
        bool hasKana = text.Any(c => c >= '\u3040' && c <= '\u30ff');
        bool hasHan = text.Any(c => c >= '\u3400' && c <= '\u9fff');
        string preferred = hasKana ? "japanese" : hasHan ? "mandarin" : "english";
        var result = new List<string>();
        foreach (string language in new[] { preferred, "japanese", "mandarin", "english" })
        {
            if (language != primary && !result.Contains(language)) result.Add(language);
        }
        return result;
    }
}

[Phonemizer("OpenSV Japanese", "OPENSV JA", "AmuCN", language: "JA")]
public sealed class OpenSvJaPhonemizer : OpenSvPhonemizerBase
{
    protected override string DefaultLanguage => "japanese";
}

[Phonemizer("OpenSV Mandarin", "OPENSV ZH", "AmuCN", language: "ZH")]
public sealed class OpenSvZhPhonemizer : OpenSvPhonemizerBase
{
    protected override string DefaultLanguage => "mandarin";
}

[Phonemizer("OpenSV English", "OPENSV EN", "AmuCN", language: "EN")]
public sealed class OpenSvEnPhonemizer : OpenSvPhonemizerBase
{
    protected override string DefaultLanguage => "english";
}
