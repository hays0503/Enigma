using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace EnigmaMod
{
    internal enum DecryptionLoadResult { NoFile, Loaded, Mismatch, ParseError }

    /// <summary>
    /// Where decryption progress lives on disk (extracted from DecryptionRegistry):
    /// one file per career, so playing one career can no longer overwrite another
    /// career's decryptions (the single decryption.json was rewritten with the
    /// current career's states on every save).
    ///
    /// The pre-split decryption.json is moved once into its career's file and
    /// kept as decryption.json.migrated; nothing is deleted.
    /// </summary>
    internal sealed class DecryptionStore
    {
        internal const string LegacyFileName = "decryption.json";
        internal const string MigratedSuffix = ".migrated";
        private const string LogTag = "[EnigmaMod] DecryptionStore";
        private const int MaxReadableNameLength = 60;

        internal string Directory { get; private set; }

        internal DecryptionStore(string directory)
        {
            Directory = directory;
        }

        /// <summary>The file of one career: a readable part of the id plus a hash
        /// of the whole id, so ids differing only in unsafe characters never share it.</summary>
        internal static string FileNameFor(string campaignId)
        {
            var readable = new StringBuilder(campaignId.Length);
            foreach (char c in campaignId)
            {
                if (readable.Length >= MaxReadableNameLength) break;
                bool safe = c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-';
                readable.Append(safe ? c : '_');
            }
            uint hash = 2166136261u;
            foreach (char c in campaignId)
                hash = unchecked((hash ^ c) * 16777619u);
            return "decryption-" + readable + "-" + hash.ToString("x8") + ".json";
        }

        internal string PathFor(string campaignId)
        {
            return Path.Combine(Directory, FileNameFor(campaignId));
        }

        internal DecryptionLoadResult Load(string campaignId, out DecryptionSaveData data)
        {
            data = null;
            string path = PathFor(campaignId);
            if (!File.Exists(path))
            {
                EnigmaLog.Info($"{LogTag}.Load: no save file at '{path}'");
                return DecryptionLoadResult.NoFile;
            }
            string json = File.ReadAllText(path);
            data = DecryptionJson.Read(json);
            if (data == null)
            {
                string bak = path + ".bak";
                if (File.Exists(bak))
                {
                    try
                    {
                        var backupData = DecryptionJson.Read(File.ReadAllText(bak));
                        if (backupData != null && string.Equals(backupData.CampaignId, campaignId, StringComparison.Ordinal))
                        {
                            Debug.LogWarning($"{LogTag}.Load: primary '{path}' unreadable; recovered from backup '{bak}'");
                            data = backupData;
                            return DecryptionLoadResult.Loaded;
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"{LogTag}.Load: failed reading backup '{bak}' ({e.Message})");
                    }
                }
                Debug.LogWarning($"{LogTag}.Load: failed to parse '{path}' (jsonLen={json.Length})");
                return DecryptionLoadResult.ParseError;
            }
            if (!string.Equals(data.CampaignId, campaignId, StringComparison.Ordinal))
            {
                EnigmaLog.Info($"{LogTag}.Load: CampaignId mismatch in '{path}' (stored='{data.CampaignId}', current='{campaignId}')");
                data = null;
                return DecryptionLoadResult.Mismatch;
            }
            return DecryptionLoadResult.Loaded;
        }

        /// <summary>
        /// F1 guard: true when writing an empty set for <paramref name="campaignId"/>
        /// would replace a file that holds states, or a file that cannot be read
        /// (it may still hold decryptions a fixed build can recover).
        /// </summary>
        internal bool WouldWipe(string campaignId)
        {
            string path = PathFor(campaignId);
            try
            {
                if (!File.Exists(path))
                    return false;
                var existing = DecryptionJson.Read(File.ReadAllText(path));
                if (existing == null)
                {
                    Debug.LogWarning($"{LogTag}.Save: '{path}' is unreadable; not replacing it with an empty set");
                    return true;
                }
                if (!string.Equals(existing.CampaignId, campaignId, StringComparison.Ordinal))
                    return false;
                return existing.States != null && existing.States.Count > 0;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.Save: cannot check '{path}' ({e.Message}); not replacing it with an empty set");
                return true;
            }
        }

        /// <summary>F5: writes via a temp file + replace (keeping the previous valid
        /// save in .bak), so a crash mid-write or later corruption cannot lose progress.</summary>
        internal void Write(DecryptionSaveData data)
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.CreateDirectory(Directory);
                EnigmaLog.Info($"{LogTag}.Write: created directory '{Directory}'");
            }
            string path = PathFor(data.CampaignId);
            string tmp = path + ".tmp";
            string bak = path + ".bak";
            bool keepBackup = false;
            if (File.Exists(path))
            {
                try { keepBackup = DecryptionJson.Read(File.ReadAllText(path)) != null; }
                catch { keepBackup = false; }
            }
            File.WriteAllText(tmp, DecryptionJson.Write(data));
            try
            {
                if (File.Exists(path))
                    File.Replace(tmp, path, keepBackup ? bak : null);
                else
                    File.Move(tmp, path);
            }
            catch (Exception e)
            {
                // Fallback for filesystems where Replace is unsupported.
                EnigmaLog.Info($"{LogTag}.Write: replace failed ({e.Message}), copying instead");
                if (keepBackup)
                {
                    try { File.Copy(path, bak, true); }
                    catch { }
                }
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
        }

        /// <summary>
        /// Moves the pre-split decryption.json into its career's file (unless that
        /// career already has one) and renames it to decryption.json.migrated.
        /// An unreadable legacy file is left where it is.
        /// </summary>
        internal void MigrateLegacy()
        {
            string legacy = Path.Combine(Directory, LegacyFileName);
            try
            {
                if (!File.Exists(legacy))
                    return;
                var data = DecryptionJson.Read(File.ReadAllText(legacy));
                if (data == null || string.IsNullOrEmpty(data.CampaignId))
                {
                    Debug.LogWarning($"{LogTag}.MigrateLegacy: '{legacy}' is unreadable or has no career; left in place");
                    return;
                }
                string target = PathFor(data.CampaignId);
                if (!File.Exists(target))
                    File.Copy(legacy, target);
                string migrated = legacy + MigratedSuffix;
                if (File.Exists(migrated))
                    migrated = legacy + "." + DateTime.UtcNow.Ticks + MigratedSuffix;
                File.Move(legacy, migrated);
                Debug.Log($"{LogTag}.MigrateLegacy: career '{data.CampaignId}' moved to '{Path.GetFileName(target)}', old file kept as '{Path.GetFileName(migrated)}'");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.MigrateLegacy: FAILED, '{legacy}' left in place — {e.Message}");
            }
        }
    }
}
