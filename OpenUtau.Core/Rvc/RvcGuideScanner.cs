using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenUtau.Classic;
using Serilog;

namespace RvcVoice;

/// <summary>一个可作 RVC 引导的 UTAU 声库。</summary>
internal sealed record RvcGuideCandidate(string Directory, string Name, string DefaultPhonemizer);

/// <summary>
/// 直接递归扫描歌手根目录，找带 character.txt / character.yaml 且存在 oto.ini 的 UTAU 声库。
/// 不依赖 SingerManager，也不要求声库被登记为普通歌手。
/// </summary>
internal static class RvcGuideScanner
{
    public static IReadOnlyList<RvcGuideCandidate> Scan(IEnumerable<string> roots)
    {
        var result = new List<RvcGuideCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int scannedRoots = 0;
        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            scannedRoots++;
            foreach (string directory in EnumerateCandidateDirectories(root))
            {
                string full;
                try { full = Path.GetFullPath(directory); } catch { continue; }
                if (!seen.Add(full)) continue;
                if (File.Exists(Path.Combine(full, RvcVoiceIds.ManifestFileName))) continue;
                if (!HasOto(full)) continue;
                try
                {
                    var bank = new Voicebank
                    {
                        File = Path.Combine(full, VoicebankLoader.kCharTxt),
                        BasePath = root,
                    };
                    VoicebankLoader.LoadInfo(bank, bank.File, root);
                    string name = string.IsNullOrWhiteSpace(bank.Name)
                        ? Path.GetFileName(full)
                        : bank.Name;
                    result.Add(new RvcGuideCandidate(full, name, bank.DefaultPhonemizer ?? string.Empty));
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "读取 RVC 引导声库失败 {Directory}", full);
                }
            }
        }
        Log.Information("RVC 引导扫描：{Roots} 个根目录，{Count} 个候选", scannedRoots, result.Count);
        return result;
    }

    static IEnumerable<string> EnumerateCandidateDirectories(string root)
    {
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (string pattern in new[] { VoicebankLoader.kCharTxt, VoicebankLoader.kCharYaml })
        {
            foreach (string file in EnumerateFiles(root, pattern))
            {
                string? directory = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(directory)) directories.Add(directory);
            }
        }
        return directories.OrderBy(directory => directory, StringComparer.Ordinal);
    }

    static IEnumerable<string> EnumerateFiles(string root, string pattern)
    {
        try { return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    static bool HasOto(string directory)
    {
        try
        {
            return File.Exists(Path.Combine(directory, VoicebankLoader.kOtoIni))
                || Directory.EnumerateFiles(directory, VoicebankLoader.kOtoIni, SearchOption.AllDirectories).Any();
        }
        catch { return false; }
    }
}
