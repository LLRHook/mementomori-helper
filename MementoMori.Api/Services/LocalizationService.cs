using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Enums;
using Microsoft.Extensions.Logging;

namespace MementoMori.Api.Services
{
    [RegisterScoped]
    [AutoConstructor]
    public partial class LocalizationService
    {
        private readonly ILogger<LocalizationService> _logger;

        /// <summary>
        /// Cache entry: source file modification time + merged dictionary + manifest.
        /// </summary>
        private sealed record Entry(long Stamp, IReadOnlyDictionary<string, string> Resources, LocalizationManifest Manifest);

        /// <summary>
        /// One copy is cached per language. Master data is overwritten by MasterDataService once an hour,
        /// so the source file's modification time is used as the version number: re-read as soon as the file changes, and also re-read after a process restart.
        /// At most 14 languages x ~30k entries, so the memory ceiling is fixed.
        /// </summary>
        private static readonly ConcurrentDictionary<LanguageType, Entry> Cache = new();

        private static readonly object Gate = new();

        public IReadOnlyDictionary<string, string> GetResources(LanguageType lang)
        {
            return GetEntry(lang).Resources;
        }

        public LocalizationManifest GetManifest(LanguageType lang)
        {
            return GetEntry(lang).Manifest;
        }

        /// <summary>
        /// Master data: called by MasterDataService after an update. Even if the file timestamp did not change (e.g. replaced within the same second),
        /// the next request will still re-read it.
        /// </summary>
        public static void Invalidate()
        {
            Cache.Clear();
        }

        private Entry GetEntry(LanguageType lang)
        {
            var stamp = GetStamp(lang);
            if (Cache.TryGetValue(lang, out var cached) && cached.Stamp == stamp) return cached;

            lock (Gate)
            {
                if (Cache.TryGetValue(lang, out cached) && cached.Stamp == stamp) return cached;

                var entry = Build(lang, stamp);

                // Do not cache when the read fails (the file is being overwritten, or the language pack does not exist); retry on the next request
                if (entry.Resources.Count > 0) Cache[lang] = entry;

                return entry;
            }
        }

        /// <summary>
        /// The latest modification time among the language's own file + the English file (used as the merge fallback).
        /// Returns 0 when the file does not exist, so it is re-read automatically once the file is restored.
        /// </summary>
        private static long GetStamp(LanguageType lang)
        {
            var stamp = GetLastWriteTicks(lang);
            if (lang != LanguageType.enUS) stamp = Math.Max(stamp, GetLastWriteTicks(LanguageType.enUS));
            return stamp;
        }

        private static long GetLastWriteTicks(LanguageType lang)
        {
            try
            {
                var path = Path.Combine("Master", MementoMori.Ortega.Share.Master.Table.TextResourceTable.GetMbName(lang));
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private Entry Build(LanguageType lang, long stamp)
        {
            var resources = ReadAllOrNull(lang) ?? new Dictionary<string, string>();

            // Some languages' game text has empty entries or whole missing sections; fill them in with English, otherwise the frontend shows blanks
            if (lang != LanguageType.enUS)
            {
                var english = ReadAllOrNull(LanguageType.enUS);
                if (english != null)
                {
                    foreach (var (key, text) in english)
                    {
                        if (!resources.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                        {
                            resources[key] = text;
                        }
                    }
                }
            }

            var json = JsonSerializer.Serialize(resources);
            var manifest = new LocalizationManifest
            {
                Language = lang.ToString(),
                Hash = ComputeHash(json),
                Count = resources.Count,
                LastUpdated = stamp > 0 ? new DateTimeOffset(new DateTime(stamp, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            return new Entry(stamp, resources, manifest);
        }

        private Dictionary<string, string>? ReadAllOrNull(LanguageType lang)
        {
            try
            {
                return Masters.TextResourceTable.ReadAll(lang);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading text resources for {Lang}", lang);
                return null;
            }
        }

        private static string ComputeHash(string input)
        {
            using var md5 = MD5.Create();
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = md5.ComputeHash(bytes);
            return Convert.ToHexString(hash);
        }
    }

    public class LocalizationManifest
    {
        public string Language { get; set; }
        public string Hash { get; set; }
        public int Count { get; set; }
        public long LastUpdated { get; set; }
    }
}
