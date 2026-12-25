using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OpenUtau.Api;
using OpenUtau.Core;
using OpenUtau.Core.DiffSinger;
using OpenUtau.Core.Ustx;
using OpenUtau.Core.Util;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>歌手试听目前不支持该声库的语言；<see cref="Language"/> 为空表示没能判断出语言。</summary>
/// <param name="language">声库的语言名（英文），未知时为 null。</param>
public sealed class AuditionLanguageNotSupportedException(string? language) : Exception(MessageFor(language))
{
    /// <summary>声库的语言名，未知时为 null。</summary>
    public string? Language { get; } = language;

    private static string MessageFor(string? language) => language == null
        ? "A singer audition for this voicebank's language is coming soon."
        : $"A singer audition for {language} is coming soon.";
}

/// <summary>
/// 决定试听用哪个音素器：声库自己声明了就用它的；没声明就看声库里装的是什么
/// （日文就锁定日文音素器，再按别名形式分 CV / VCV / CVVC）。只有日文声库能试听，其他语言给出“即将支持”的提示。
/// </summary>
public static class SingerAuditionPlanner
{
    private const string DefaultPhonemizerName = "OpenUtau.Core.DefaultPhonemizer";
    private const string JapaneseVcv = "OpenUtau.Plugin.Builtin.JapaneseVCVPhonemizer";
    private const string JapaneseCvvc = "OpenUtau.Plugin.Builtin.JapaneseCVVCPhonemizer";
    private const string JapanesePresamp = "OpenUtau.Plugin.Builtin.JapanesePresampPhonemizer";
    private const string DiffSingerJapanese = "OpenUtau.Core.DiffSinger.DiffSingerJapanesePhonemizer";

    /// <summary>声库名里带的语言关键字 → 语言名。</summary>
    private static readonly (string Keyword, string Language)[] PhonemizerLanguages =
    [
        ("toja", "Japanese"), ("japanese", "Japanese"),
        ("chinese", "Chinese"), ("jyutping", "Chinese"), ("cantonese", "Chinese"), ("mandarin", "Chinese"),
        ("korean", "Korean"), ("english", "English"), ("arpa", "English"), ("russian", "Russian"),
        ("french", "French"), ("german", "German"), ("spanish", "Spanish"), ("italian", "Italian"),
        ("portuguese", "Portuguese"), ("filipino", "Filipino"), ("polish", "Polish"), ("thai", "Thai"),
        ("vietnamese", "Vietnamese"), ("indonesian", "Indonesian"), ("ukrainian", "Ukrainian"),
    ];

    private static readonly Regex KanaPattern = new(@"[\u3040-\u30ff]", RegexOptions.Compiled);
    private static readonly Regex HangulPattern = new(@"[\uac00-\ud7af\u1100-\u11ff]", RegexOptions.Compiled);
    private static readonly Regex CyrillicPattern = new(@"[\u0400-\u04ff]", RegexOptions.Compiled);
    private static readonly Regex HanPattern = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
    private static readonly Regex RomajiMora = new(@"^(?:[kgsztdnhbpmyrwfjv]y?|ch|sh|ts|dz|ky|gy|ny|hy|by|py|my|ry)?[aiueo]$|^[nN]$|^(?:cl|pau|R)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PinyinMarker = new(@"(?:^(?:zh|ch|sh)?[a-z]*(?:ang|eng|ong|iao|uan|ian|iang|uang)\d?$)|^(?:xu|qu|ju|yu|x[iu]|q[iu])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ArpaMarker = new(@"^(?:ae|ah|ao|aw|ay|dh|eh|er|ey|hh|ih|iy|ng|ow|oy|th|uh|uw|zh)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex VowelOrBoundary = new(@"^(?:[aiueonN]|-|R|[あいうえおん])$", RegexOptions.Compiled);
    private static readonly Regex VcvTail = new(@"^[aiueo][ \-]?[kgsztdnhbpmyrwfjv]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>选出试听用的音素器名；语言不是日文时抛出 <see cref="AuditionLanguageNotSupportedException"/>。</summary>
    public static string ChoosePhonemizer(USinger singer)
    {
        singer.EnsureLoaded();
        string? specified = singer.DefaultPhonemizer;
        bool hasSpecified = !string.IsNullOrWhiteSpace(specified) && PhonemizerFactory.Get(specified) != null;

        // 1. 声库自己指定了音素器：按它的语言判断，是日文就直接用。
        if (hasSpecified)
        {
            string? language = LanguageFromPhonemizerName(specified!);
            if (language == "Japanese") return specified!;
            if (language != null) throw new AuditionLanguageNotSupportedException(language);
        }

        // 2. 没声明（或声明的是通用音素器）：看声库里装的内容。
        bool diffSinger = singer.SingerType == USingerType.DiffSinger;
        string? detected = diffSinger ? DetectDiffSingerLanguage(singer) : DetectClassicLanguage(singer, out _);
        if (detected != "Japanese") throw new AuditionLanguageNotSupportedException(detected);
        if (hasSpecified) return specified!;

        // 3. 日文声库：DiffSinger 用日文音素器；UTAU 按别名形式分 VCV / CVVC / CV。
        if (diffSinger) return PhonemizerFactory.Get(DiffSingerJapanese) != null ? DiffSingerJapanese : DefaultPhonemizerName;
        DetectClassicLanguage(singer, out string style);
        if (File.Exists(Path.Combine(singer.Location, "presamp.ini")) && PhonemizerFactory.Get(JapanesePresamp) != null) return JapanesePresamp;
        string choice = style switch { "VCV" => JapaneseVcv, "CVVC" => JapaneseCvvc, _ => DefaultPhonemizerName };
        return PhonemizerFactory.Get(choice) != null ? choice : DefaultPhonemizerName;
    }

    private static string? LanguageFromPhonemizerName(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach ((string keyword, string language) in PhonemizerLanguages)
            if (lower.Contains(keyword)) return language;
        return null;
    }

    /// <summary>从 UTAU 声库的别名判断语言，并给出别名形式（CV / VCV / CVVC）。</summary>
    private static string? DetectClassicLanguage(USinger singer, out string style)
    {
        style = "CV";
        List<string> aliases = [.. singer.Otos.Select(oto => oto.Alias ?? string.Empty).Where(alias => alias.Length > 0)];
        if (aliases.Count == 0) return null;
        double Ratio(Func<string, bool> test) => aliases.Count(test) / (double)aliases.Count;

        if (Ratio(KanaPattern.IsMatch) >= 0.3) { style = StyleOf(aliases); return "Japanese"; }
        if (Ratio(HangulPattern.IsMatch) >= 0.3) return "Korean";
        if (Ratio(CyrillicPattern.IsMatch) >= 0.3) return "Russian";
        if (Ratio(HanPattern.IsMatch) >= 0.3) return "Chinese";

        List<string> tokens = [.. aliases.Select(LastToken)];
        if (tokens.Count(token => PinyinMarker.IsMatch(token)) / (double)tokens.Count >= 0.1) return "Chinese";
        if (tokens.Count(token => ArpaMarker.IsMatch(token)) / (double)tokens.Count >= 0.03) return "English";
        if (tokens.Count(token => RomajiMora.IsMatch(token)) / (double)tokens.Count >= 0.6) { style = StyleOf(aliases); return "Japanese"; }
        return null;
    }

    /// <summary>去掉 "a ba" 里的前缀、"_ba" 的下划线和音高后缀，只留最后的音节。</summary>
    private static string LastToken(string alias)
    {
        string token = alias.Trim().TrimStart('_', '-', '*').Trim();
        int space = token.LastIndexOf(' ');
        if (space >= 0) token = token[(space + 1)..];
        return Regex.Replace(token, @"[\d#]+$", string.Empty);
    }

    private static string StyleOf(List<string> aliases)
    {
        int total = aliases.Count;
        // VCV："a ba"、"- ba"、"_ba" 这类带前一个元音/静音前缀的别名。
        int vcv = aliases.Count(alias =>
        {
            string[] parts = alias.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (parts.Length == 2 && VowelOrBoundary.IsMatch(parts[0]) && !VcvTail.IsMatch(alias))
                   || (alias.StartsWith('_') && alias.Length > 1);
        });
        if (vcv / (double)total >= 0.15) return "VCV";
        // CVVC："a k" 这类元音加辅音的收尾别名。
        int cvvc = aliases.Count(alias => VcvTail.IsMatch(alias));
        if (cvvc / (double)total >= 0.05) return "CVVC";
        return "CV";
    }

    /// <summary>DiffSinger 声库的语言：先看语言表，没有就按音素表里的符号推断。</summary>
    private static string? DetectDiffSingerLanguage(USinger singer)
    {
        try
        {
            string configPath = Path.Combine(singer.Location, "dsconfig.yaml");
            if (!File.Exists(configPath)) return null;
            DsConfig config = Yaml.DefaultDeserializer.Deserialize<DsConfig>(File.ReadAllText(configPath, System.Text.Encoding.UTF8));

            if (!string.IsNullOrEmpty(config.languages))
            {
                string languagePath = Path.Combine(singer.Location, config.languages);
                if (File.Exists(languagePath))
                {
                    List<string> codes = [.. DiffSingerUtils.LoadLanguageIds(languagePath).Keys];
                    if (codes.Any(code => code.StartsWith("ja", StringComparison.OrdinalIgnoreCase))) return "Japanese";
                    string? first = codes.FirstOrDefault(code => !string.IsNullOrWhiteSpace(code) && code != "other");
                    if (first != null) return LanguageFromCode(first);
                }
            }

            string phonemePath = Path.Combine(singer.Location, config.phonemes ?? "phonemes.txt");
            if (!File.Exists(phonemePath)) return null;
            string text = File.ReadAllText(phonemePath, System.Text.Encoding.UTF8);
            if (KanaPattern.IsMatch(text)) return "Japanese";
            HashSet<string> tokens = [.. Regex.Matches(text, @"[^\s""{}:,\[\]]+").Select(match => match.Value.ToLowerInvariant())];
            // 日文音素表里会同时出现这些拗音/促音/拨音符号。
            if (new[] { "ky", "sh", "ch", "ts", "cl", "n" }.Count(tokens.Contains) >= 5 && !tokens.Contains("zh")) return "Japanese";
            if (new[] { "zh", "ang", "eng", "ong", "iao" }.Count(tokens.Contains) >= 3) return "Chinese";
            if (tokens.Count(ArpaMarker.IsMatch) >= 3) return "English";
            return null;
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "试听：判断 DiffSinger 声库语言失败 {Singer}", singer.Id);
            return null;
        }
    }

    private static string LanguageFromCode(string code) => code.ToLowerInvariant().Split('/', '-', '_')[0] switch
    {
        "ja" => "Japanese", "zh" or "cmn" or "yue" => "Chinese", "ko" => "Korean", "en" => "English", "ru" => "Russian",
        "fr" => "French", "de" => "German", "es" => "Spanish", "it" => "Italian", "pt" => "Portuguese",
        "fil" or "tl" => "Filipino", "pl" => "Polish", "th" => "Thai", "vi" => "Vietnamese", "id" => "Indonesian",
        "uk" => "Ukrainian", _ => code,
    };
}
