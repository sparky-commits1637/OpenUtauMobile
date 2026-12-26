using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OpenUtau.Api;
using OpenUtau.Core;
using OpenUtau.Core.Format;
using OpenUtau.Core.Ustx;
using Serilog;

namespace OpenUtauMobile.Services;

/// <summary>
/// 歌手试听：用随应用附带的演示歌曲（主唱旋律加伴奏）让所选歌手唱一遍。
/// 主唱旋律放进一个临时工程，不会碰用户正在编辑的工程；渲染结果与伴奏混合后缓存，同一歌手再次试听直接播放。
/// </summary>
public static class SingerAuditionService
{
    private const string LeadAsset = "avares://OpenUtauMobile/Assets/Audition/audition-lead.ustx";
    private const string InstrumentalAsset = "avares://OpenUtauMobile/Assets/Audition/audition-instrumental.wav";

    /// <summary>伴奏音量，让人声更突出。</summary>
    private const float InstrumentalVolume = 0.8f;

    /// <summary>试听文件和临时工程所在的目录。</summary>
    private static string AuditionDirectory => Path.Combine(PathManager.Inst.CachePath, "audition");

    /// <summary>某个歌手的试听缓存文件路径。</summary>
    private static string CachePathOf(USinger singer)
    {
        string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(singer.Id + "|" + singer.Location))).ToLowerInvariant()[..16];
        // v2：旧版本曾缓存过只有伴奏的无人声文件，换个前缀让它们不再被当成有效缓存。
        return Path.Combine(AuditionDirectory, $"audition-v2-{key}.wav");
    }

    private static bool _legacyCleaned;

    /// <summary>删除旧版本留下的试听缓存（文件名是 audition-加 16 位十六进制）。</summary>
    private static void CleanLegacyCache()
    {
        if (_legacyCleaned) return;
        _legacyCleaned = true;
        try
        {
            foreach (string file in Directory.EnumerateFiles(AuditionDirectory, "audition-*.wav"))
            {
                if (Regex.IsMatch(Path.GetFileName(file), @"^audition-[0-9a-f]{16}\.wav$")) File.Delete(file);
            }
        }
        catch (Exception exception) { Log.Warning(exception, "清理旧试听缓存失败"); }
    }

    /// <summary>读取人声文件的峰值（0 到 1），用来识别“渲染成功但全是静音”。</summary>
    private static float PeakOf(string path)
    {
        using WaveFileReader reader = new(path);
        ISampleProvider samples = reader.ToSampleProvider();
        float[] buffer = new float[8192];
        float peak = 0;
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
        }
        return peak;
    }

    /// <summary>该歌手的试听是否已经渲染并缓存。</summary>
    public static bool IsPrepared(USinger singer)
    {
        string path = CachePathOf(singer);
        return File.Exists(path) && new FileInfo(path).Length > 0;
    }

    /// <summary>
    /// 渲染试听文件；已有同一歌手的缓存时直接返回。渲染前先逐个音符检查歌手能否唱出，
    /// 唱不出的音符直接去掉，其余照常渲染；如果整首都没有能唱的音，就换成通用元音重试。
    /// </summary>
    /// <param name="singer">要试听的歌手。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<AuditionResult> RenderAsync(USinger singer, CancellationToken ct)
    {
        Directory.CreateDirectory(AuditionDirectory);
        CleanLegacyCache();
        string finalPath = CachePathOf(singer);
        if (IsPrepared(singer)) return new AuditionResult(finalPath, 0, 0, false);

        // 先判断语言并选好音素器：不是日文的声库在这里就会得到“即将支持”的提示，不做任何渲染。
        string phonemizerName = await Task.Run(() => SingerAuditionPlanner.ChoosePhonemizer(singer), ct);

        string key = Path.GetFileNameWithoutExtension(finalPath);
        string projectPath = Path.Combine(AuditionDirectory, key + ".ustx");
        string instrumentalPath = Path.Combine(AuditionDirectory, "audition-instrumental.wav");
        string vocalPath = Path.Combine(AuditionDirectory, key + "-vocal.wav");
        if (!File.Exists(instrumentalPath)) CopyAsset(InstrumentalAsset, instrumentalPath, overwrite: false);

        try
        {
            AuditionResult? result = null;
            // 第一轮：去掉唱不出的音符；渲染仍然失败时，第二轮整首换成通用元音。
            for (int attempt = 0; attempt < 2 && result == null; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                CopyAsset(LeadAsset, projectPath, overwrite: true);
                TryDelete(vocalPath);
                try
                {
                    UProject project = Formats.ReadProject([projectPath]) ?? throw new InvalidDataException("The demo project could not be read.");
                    (int total, int skipped, bool fallback) = await Task.Run(() => PrepareProject(project, singer, phonemizerName, forceFallback: attempt == 1), ct);

                    // 试听要逐音符精确渲染，不使用预览时的邻近复用。
                    using (OpenUtau.Classic.NoteRenderMemory.BeginExact())
                    {
                        await PlaybackManager.Inst.RenderMixdown(project, vocalPath);
                    }
                    ct.ThrowIfCancellationRequested();
                    if (!File.Exists(vocalPath)) throw new IOException("The singer could not be rendered.");
                    // 渲染“成功”但整段是静音，不能当成功：否则只会听到伴奏，还会被缓存起来。
                    float peak = PeakOf(vocalPath);
                    Log.Information("试听人声渲染完成：{Singer} 音符 {Total}，峰值 {Peak:F4}", singer.Id, total, peak);
                    if (peak < 0.001f) throw new InvalidOperationException("The voicebank rendered no sound for the demo song.");

                    await Task.Run(() => Mix(vocalPath, instrumentalPath, finalPath), ct);
                    result = new AuditionResult(finalPath, total, skipped, fallback);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception exception)
                {
                    Log.Warning(exception, "试听渲染第 {Attempt} 轮失败：{Singer}", attempt + 1, singer.Id);
                    if (attempt == 1) throw;
                }
            }
            return result!;
        }
        catch
        {
            TryDelete(finalPath);
            throw;
        }
        finally
        {
            TryDelete(vocalPath);
            TryDelete(projectPath);
        }
    }

    /// <summary>通用元音，整首都没有歌手能唱的音时依次尝试。</summary>
    private static readonly string[] FallbackLyrics = ["あ", "a", "la", "ah", "ba", "啊", "아"];

    /// <summary>把演示工程配置成所选歌手，并去掉唱不出的音符；返回总音符数、去掉的数量、是否用了通用元音。</summary>
    private static (int Total, int Skipped, bool UsedFallback) PrepareProject(UProject project, USinger singer, string phonemizerName, bool forceFallback)
    {
        UTrack track = project.tracks[0];
        track.Singer = singer;
        // 渲染器与重采样器按新歌手类型和用户的默认设置重新决定；音素器用前面选好的。
        track.RendererSettings = new URenderSettings();
        singer.EnsureLoaded();
        PhonemizerFactory? factory = PhonemizerFactory.Get(phonemizerName);
        if (factory != null) track.Phonemizer = factory.Create();

        UVoicePart part = project.parts.OfType<UVoicePart>().First();
        List<UNote> notes = [.. part.notes];
        int total = notes.Count;
        bool usedFallback = false;
        HashSet<UNote> unsingable = forceFallback ? new HashSet<UNote>(notes) : FindUnsingable(project, track, singer, notes);

        if (unsingable.Count >= total)
        {
            // 没有一个音符能唱：把歌词换成通用元音再试，保留原旋律。
            foreach (string lyric in FallbackLyrics)
            {
                foreach (UNote note in notes) note.lyric = lyric;
                HashSet<UNote> candidate = FindUnsingable(project, track, singer, notes);
                if (candidate.Count < total)
                {
                    unsingable = candidate;
                    usedFallback = true;
                    break;
                }
            }
            if (!usedFallback) throw new InvalidOperationException("This voicebank can't sing any of the demo song's sounds.");
        }

        foreach (UNote note in unsingable) part.notes.Remove(note);
        project.ValidateFull();
        WaitForPhonemes(part, total - unsingable.Count);
        return (total, unsingable.Count, usedFallback);
    }

    /// <summary>
    /// 音素是后台异步算出来的，渲染前要等它们落到工程里，否则声部是空的、只会听到伴奏。
    /// 等到大部分音符都有了音素并且数量稳定一小会儿为止。
    /// </summary>
    private static void WaitForPhonemes(UVoicePart part, int expectedNotes)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(40);
        int lastCount = -1;
        int stableRounds = 0;
        while (DateTime.UtcNow < deadline)
        {
            List<UPhoneme> phonemes;
            lock (part) { phonemes = [.. part.phonemes]; }
            int covered = phonemes.Select(phoneme => phoneme.Parent).Distinct().Count();
            if (phonemes.Count > 0 && covered >= expectedNotes * 0.8)
            {
                stableRounds = phonemes.Count == lastCount ? stableRounds + 1 : 0;
                if (stableRounds >= 3) return;
            }
            lastCount = phonemes.Count;
            Thread.Sleep(200);
        }
        Log.Warning("试听：等待音素超时，期望 {Expected} 个音符", expectedNotes);
    }

    private static readonly Regex HintPattern = new(@"\[(.*?)\]", RegexOptions.Compiled);

    /// <summary>用歌手的音素器逐个音符试一遍，找出得不到可用音素的音符。</summary>
    private static HashSet<UNote> FindUnsingable(UProject project, UTrack track, USinger singer, List<UNote> notes)
    {
        HashSet<UNote> bad = [];
        // 用独立的音素器实例：工程自己的那个可能正被后台音素线程使用。
        Phonemizer phonemizer = PhonemizerFactory.Get(track.Phonemizer.GetType())?.Create() ?? track.Phonemizer;
        Phonemizer.Note[][] groups = [.. notes.Select(note =>
        {
            string? hint = null;
            string lyric = HintPattern.Replace(note.lyric, match => { hint = match.Groups[1].Value; return string.Empty; });
            return new[]
            {
                new Phonemizer.Note
                {
                    lyric = lyric,
                    phoneticHint = hint!,
                    tone = note.tone,
                    position = note.position,
                    duration = note.duration,
                    phonemeAttributes = [],
                },
            };
        })];

        try
        {
            phonemizer.SetSinger(singer);
            phonemizer.SetTiming(project.timeAxis);
            phonemizer.SetUp(groups, project, track);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "试听：音素器初始化失败 {Singer}", singer.Id);
            return [.. notes];
        }

        try
        {
            for (int i = 0; i < groups.Length; i++)
            {
                Phonemizer.Note? prev = i > 0 ? groups[i - 1][0] : null;
                Phonemizer.Note? next = i < groups.Length - 1 ? groups[i + 1][0] : null;
                bool prevAdjacent = prev != null && prev.Value.position + prev.Value.duration >= groups[i][0].position;
                bool nextAdjacent = next != null && groups[i][0].position + groups[i][0].duration >= next.Value.position;
                try
                {
                    Phonemizer.Result result = phonemizer.Process(
                        groups[i], prev, next,
                        prevAdjacent ? prev : null, nextAdjacent ? next : null,
                        prevAdjacent ? groups[i - 1] : []);
                    if (!AllSingable(singer, result, notes[i].tone)) bad.Add(notes[i]);
                }
                catch (Exception exception)
                {
                    Log.Debug(exception, "试听：音符 {Lyric} 无法音素化", notes[i].lyric);
                    bad.Add(notes[i]);
                }
            }
        }
        finally
        {
            try { phonemizer.CleanUp(); }
            catch (Exception exception) { Log.Warning(exception, "试听：音素器清理失败"); }
        }
        return bad;
    }

    /// <summary>音素器给出了音素，且歌手确实有对应的声音。</summary>
    private static bool AllSingable(USinger singer, Phonemizer.Result result, int tone)
    {
        if (result.phonemes == null || result.phonemes.Length == 0) return false;
        foreach (Phonemizer.Phoneme phoneme in result.phonemes)
        {
            if (phoneme.error != null || string.IsNullOrEmpty(phoneme.phoneme)) return false;
            if (singer.SingerType == USingerType.Classic)
            {
                if (!singer.TryGetMappedOto(phoneme.phoneme, tone, out _)) return false;
            }
            else if (singer.SingerType == USingerType.DiffSinger && !HasDiffSingerToken(singer, phoneme.phoneme))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>DiffSinger 歌手类型是内部类，通过反射调用它的音素词表查询。</summary>
    private static bool HasDiffSingerToken(USinger singer, string phoneme)
    {
        MethodInfo? method = singer.GetType().GetMethod("PhonemeTokenize", BindingFlags.Public | BindingFlags.Instance);
        if (method == null) return true;
        try { method.Invoke(singer, [phoneme]); return true; }
        catch (TargetInvocationException) { return false; }
    }

    /// <summary>播放试听文件，会先停掉当前的播放。</summary>
    public static void Play(string path) => PlaybackManager.Inst.PlayFile(path);

    /// <summary>停止试听。</summary>
    public static void Stop() => PlaybackManager.Inst.StopPlayback();

    /// <summary>把人声与伴奏混成一个 44.1 kHz 双声道文件。</summary>
    private static void Mix(string vocalPath, string instrumentalPath, string outputPath)
    {
        using WaveFileReader vocal = new(vocalPath);
        using WaveFileReader instrumental = new(instrumentalPath);
        ISampleProvider vocalProvider = Normalize(vocal.ToSampleProvider(), 44100);
        ISampleProvider instrumentalProvider = new VolumeSampleProvider(Normalize(instrumental.ToSampleProvider(), 44100))
        {
            Volume = InstrumentalVolume,
        };
        MixingSampleProvider mixer = new([vocalProvider, instrumentalProvider]);
        WaveFileWriter.CreateWaveFile16(outputPath, mixer);
    }

    /// <summary>统一采样率与声道数，混音要求各路格式一致。</summary>
    private static ISampleProvider Normalize(ISampleProvider source, int sampleRate)
    {
        if (source.WaveFormat.SampleRate != sampleRate) source = new WdlResamplingSampleProvider(source, sampleRate);
        if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
        return source;
    }

    private static void CopyAsset(string uri, string destination, bool overwrite)
    {
        if (!overwrite && File.Exists(destination)) return;
        using Stream source = AssetLoader.Open(new Uri(uri));
        using FileStream target = File.Create(destination);
        source.CopyTo(target);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) { Log.Warning(exception, "清理试听临时文件失败 {Path}", path); }
    }
}

/// <summary>试听渲染结果。</summary>
/// <param name="Path">试听文件路径。</param>
/// <param name="TotalNotes">演示歌曲的音符总数；命中缓存时为 0。</param>
/// <param name="SkippedNotes">因歌手唱不出而去掉的音符数。</param>
/// <param name="UsedFallback">是否整首换成了通用元音。</param>
public sealed record AuditionResult(string Path, int TotalNotes, int SkippedNotes, bool UsedFallback);
