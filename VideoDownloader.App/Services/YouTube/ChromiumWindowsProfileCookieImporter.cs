using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using VideoDownloader.App.Services.Settings;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Reads YouTube/Google-related cookies from the local Chromium profile (Chrome or Edge) on Windows:
/// SQLite <c>Cookies</c> DB + <c>Local State</c> master key (DPAPI) + AES-GCM (<c>v10</c>/<c>v11</c>).
/// No external processes — only file copy + SQLite (browser should be closed if the DB is locked).
/// </summary>
public static class ChromiumWindowsProfileCookieImporter
{
    /// <summary>Merges decrypted profile cookies into <paramref name="jar"/> (Netscape cookies should be loaded first if both are used).</summary>
    public static ChromiumProfileImportResult TryMergeInto(CookieContainer jar, UserSettings settings)
    {
        if (!settings.BrowserProfileCookieImportEnabled)
        {
            return new ChromiumProfileImportResult(0, null);
        }

        var kind = ParseKind(settings.BrowserProfileCookieSource);
        return TryMergeInto(jar, kind);
    }

    public static ChromiumBrowserProfileKind ParseKind(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return ChromiumBrowserProfileKind.Chrome;
        }

        return source.Trim() switch
        {
            BrowserProfileCookieSourceValues.Edge => ChromiumBrowserProfileKind.Edge,
            _ => ChromiumBrowserProfileKind.Chrome
        };
    }

    public static ChromiumProfileImportResult TryMergeInto(CookieContainer jar, ChromiumBrowserProfileKind kind)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ChromiumProfileImportResult(0, "Browser profile cookie import is only supported on Windows.");
        }

        try
        {
            return MergeCore(jar, kind);
        }
        catch (Exception ex)
        {
            return new ChromiumProfileImportResult(0, ex.Message);
        }
    }

    private static ChromiumProfileImportResult MergeCore(CookieContainer jar, ChromiumBrowserProfileKind kind)
    {
        var userData = GetUserDataRoot(kind);
        if (userData is null || !Directory.Exists(userData))
        {
            return new ChromiumProfileImportResult(0, $"Browser user-data folder not found ({kind}).");
        }

        var localState = Path.Combine(userData, "Local State");
        if (!File.Exists(localState))
        {
            return new ChromiumProfileImportResult(0, $"Local State file not found for {kind}.");
        }

        var masterKey = TryUnprotectMasterKey(localState);
        if (masterKey is null || masterKey.Length == 0)
        {
            return new ChromiumProfileImportResult(0, "Could not read Chromium encryption key (Local State / DPAPI).");
        }

        var cookiesDb = FindCookiesDatabase(userData);
        if (cookiesDb is null)
        {
            return new ChromiumProfileImportResult(0, $"Cookies database not found under {kind} Default profile.");
        }

        var tempCopy = Path.Combine(Path.GetTempPath(), "vd-chromium-cookies-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            File.Copy(cookiesDb, tempCopy, overwrite: true);
        }
        catch (IOException ex)
        {
            return new ChromiumProfileImportResult(
                0,
                $"Could not read browser cookie database (close {kind} and retry): {ex.Message}");
        }

        var added = 0;
        try
        {
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = tempCopy,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Shared
            }.ToString();

            using var conn = new SqliteConnection(cs);
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                SELECT host_key, name, path, is_secure, is_httponly, expires_utc, encrypted_value, value
                FROM cookies
                WHERE host_key LIKE '%youtube%'
                   OR host_key LIKE '%google%'
                """;

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var hostKey = reader.GetString(0);
                var name = reader.GetString(1);
                var pathVal = reader.IsDBNull(2) ? "/" : reader.GetString(2);
                var isSecure = reader.GetInt64(3) != 0;
                var isHttpOnly = reader.GetInt64(4) != 0;
                var expiresUtcChromium = reader.GetInt64(5);

                byte[]? enc = reader.IsDBNull(6) ? null : GetBlob(reader, 6);
                byte[]? plainLegacy = TryReadLegacyValueColumn(reader, 7);

                var valueText = TryGetCookieValue(enc, plainLegacy, masterKey);
                if (string.IsNullOrEmpty(valueText))
                {
                    continue;
                }

                DateTime? expiresForCookie = null;
                if (expiresUtcChromium > 0)
                {
                    var exp = ChromiumExpiryToUtc(expiresUtcChromium);
                    if (exp < DateTime.UtcNow)
                    {
                        continue;
                    }

                    expiresForCookie = exp;
                }

                NetscapeCookieFile.TryAddResolvedCookie(
                    jar,
                    hostKey,
                    pathVal,
                    isSecure,
                    isHttpOnly,
                    name,
                    valueText,
                    expiresForCookie);
                added++;
            }
        }
        finally
        {
            TryDelete(tempCopy);
        }

        return added == 0
            ? new ChromiumProfileImportResult(0, $"No usable YouTube/Google cookies found in {kind} profile (expired, locked, or not logged in).")
            : new ChromiumProfileImportResult(added, null);
    }

    private static byte[]? TryReadLegacyValueColumn(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        try
        {
            var t = reader.GetFieldType(ordinal);
            if (t == typeof(string))
            {
                var s = reader.GetString(ordinal);
                return s.Length == 0 ? null : Encoding.UTF8.GetBytes(s);
            }
        }
        catch
        {
            // fall through to blob
        }

        return GetBlob(reader, ordinal);
    }

    private static byte[]? GetBlob(SqliteDataReader reader, int ordinal)
    {
        try
        {
            using var ms = new MemoryStream();
            using var s = reader.GetStream(ordinal);
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string? TryGetCookieValue(byte[]? encryptedValue, byte[]? legacyValue, byte[] masterKey)
    {
        if (encryptedValue is { Length: > 0 })
        {
            return DecryptEncryptedValue(encryptedValue, masterKey);
        }

        if (legacyValue is { Length: > 0 })
        {
            return Encoding.UTF8.GetString(legacyValue);
        }

        return null;
    }

    private static string? DecryptEncryptedValue(byte[] encrypted, byte[] masterKey)
    {
        if (encrypted.Length < 3)
        {
            return null;
        }

        var prefix = Encoding.ASCII.GetString(encrypted, 0, 3);
        if (prefix is "v10" or "v11")
        {
            return DecryptAesGcm(encrypted.AsSpan(3), masterKey);
        }

        try
        {
            var dec = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return dec.Length == 0 ? null : Encoding.UTF8.GetString(dec);
        }
        catch
        {
            return null;
        }
    }

    private static string? DecryptAesGcm(ReadOnlySpan<byte> payload, byte[] key)
    {
        if (payload.Length < 12 + 16 || key.Length != 32)
        {
            return null;
        }

        // Chromium: 12-byte nonce, then ciphertext, 16-byte GCM tag at the end.
        var nonce = payload[..12];
        var ct = payload[12..^16];
        var tag = payload[^16..];
        var plain = new byte[ct.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, ct, tag, plain);
            var s = Encoding.UTF8.GetString(plain).TrimEnd('\0');
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch
        {
            return null;
        }
    }

    private static DateTime ChromiumExpiryToUtc(long expiresUtc)
    {
        var epoch = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return epoch.AddTicks(expiresUtc * 10);
    }

    private static byte[]? TryUnprotectMasterKey(string localStatePath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(localStatePath));
            if (!doc.RootElement.TryGetProperty("os_crypt", out var osCrypt))
            {
                return null;
            }

            if (!osCrypt.TryGetProperty("encrypted_key", out var keyEl))
            {
                return null;
            }

            var b64 = keyEl.GetString();
            if (string.IsNullOrEmpty(b64))
            {
                return null;
            }

            var bytes = Convert.FromBase64String(b64);
            if (bytes.Length <= 5)
            {
                return null;
            }

            // Chromium prefixes DPAPI-wrapped key with ASCII "DPAPI"
            var blob = new byte[bytes.Length - 5];
            Buffer.BlockCopy(bytes, 5, blob, 0, blob.Length);
            return ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetUserDataRoot(ChromiumBrowserProfileKind kind)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return kind switch
        {
            ChromiumBrowserProfileKind.Chrome => Path.Combine(local, "Google", "Chrome", "User Data"),
            ChromiumBrowserProfileKind.Edge => Path.Combine(local, "Microsoft", "Edge", "User Data"),
            _ => null
        };
    }

    private static string? FindCookiesDatabase(string userDataRoot)
    {
        var network = Path.Combine(userDataRoot, "Default", "Network", "Cookies");
        if (File.Exists(network))
        {
            return network;
        }

        var legacy = Path.Combine(userDataRoot, "Default", "Cookies");
        return File.Exists(legacy) ? legacy : null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // temp cleanup best-effort
        }
    }

    public readonly record struct ChromiumProfileImportResult(int CookiesAdded, string? ErrorMessage);
}
