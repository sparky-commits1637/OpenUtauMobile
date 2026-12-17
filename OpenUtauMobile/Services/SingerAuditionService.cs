using System;
using System.IO;
using System.Linq;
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

    /// <summary>渲染试听文件并返回路径；已有同一歌手的缓存时直接返回。需要在 UI 线程调用，渲染本身在后台进行。</summary>
    /// <param name="singer">要试听的歌手。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<string> RenderAsync(USinger singer, CancellationToken ct)
    {
        Directory.CreateDirectory(AuditionDirectory);
        string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(singer.Id + "|" + singer.Location))).ToLowerInvariant()[..16];
        string finalPath = Path.Combine(AuditionDirectory, $"audition-{key}.wav");
        if (File.Exists(finalPath) && new FileInfo(finalPath).Length > 0) return finalPath;

        string projectPath = Path.Combine(AuditionDirectory, $"audition-{key}.ustx");
        string instrumentalPath = Path.Combine(AuditionDirectory, "audition-instrumental.wav");
        string vocalPath = Path.Combine(AuditionDirectory, $"audition-{key}-vocal.wav");
        CopyAsset(LeadAsset, projectPath, overwrite: true);
        if (!File.Exists(instrumentalPath)) CopyAsset(InstrumentalAsset, instrumentalPath, overwrite: false);

        try
        {
            ct.ThrowIfCancellationRequested();
            UProject project = Formats.ReadProject([projectPath]) ?? throw new InvalidDataException("The demo project could not be read.");
            UTrack track = project.tracks[0];
            track.Singer = singer;
            // 渲染器与重采样器按新歌手重新决定；音素器优先用声库自己声明的。
            track.RendererSettings = new URenderSettings();
            string? phonemizerName = singer.DefaultPhonemizer;
            PhonemizerFactory? factory = string.IsNullOrWhiteSpace(phonemizerName) ? null : PhonemizerFactory.Get(phonemizerName);
            if (factory != null) track.Phonemizer = factory.Create();
            project.ValidateFull();

            // 试听要逐音符精确渲染，不使用预览时的邻近复用。
            using (OpenUtau.Classic.NoteRenderMemory.BeginExact())
            {
                await PlaybackManager.Inst.RenderMixdown(project, vocalPath);
            }
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(vocalPath)) throw new IOException("The singer could not be rendered.");

            await Task.Run(() => Mix(vocalPath, instrumentalPath, finalPath), ct);
            return finalPath;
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
