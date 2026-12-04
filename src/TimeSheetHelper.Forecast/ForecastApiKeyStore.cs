using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace TimeSheetHelper.Forecast;

/// <summary>The API key of Forecast's REST API (« X-FORECAST-API-KEY »), only used for internal time.</summary>
public interface IForecastApiKeyStore
{
    /// <summary>The key, or null when none is configured.</summary>
    string? Get();

    void Set(string key);

    void Clear();
}

/// <summary>
/// The REST API key in one file encrypted for the current Windows user (DPAPI). The key gives full access to the company's Forecast
/// account: it is never written in clear, logged nor shown again once saved.
/// </summary>
public sealed class ForecastApiKeyStore(IOptions<ForecastOptions> options) : IForecastApiKeyStore
{
    private static readonly byte[] Entropy = "TimeSheetHelper.Forecast.RestApiKey"u8.ToArray();
    private readonly object _gate = new();

    private string File => options.Value.ResolvedApiKeyFile;

    public string? Get()
    {
        lock (_gate)
        {
            try
            {
                if (!System.IO.File.Exists(File))
                    return null;
                var key = Encoding.UTF8.GetString(ProtectedData.Unprotect(System.IO.File.ReadAllBytes(File), Entropy, DataProtectionScope.CurrentUser));
                return string.IsNullOrWhiteSpace(key) ? null : key;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Unreadable (other user, corrupted): no key, internal time is entered by hand until a key is saved again.
                return null;
            }
        }
    }

    public void Set(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllBytes(File, ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Entropy, DataProtectionScope.CurrentUser));
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (System.IO.File.Exists(File))
                System.IO.File.Delete(File);
        }
    }
}
