using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Close.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Close.HttpClients;

/// <inheritdoc cref="ICloseOpenApiHttpClient" />
public sealed class CloseOpenApiHttpClient : ICloseOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _config;
    private string? _httpClientCacheKey;

    private static readonly Uri _prodBaseAddress = new("https://api.close.com/api/v1");

    public CloseOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _config = config;
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return _httpClientCache.Get(Volatile.Read(ref _httpClientCacheKey) ?? InitializeCacheKey(), _config, static config =>
        {
            string? baseUrl = config["Close:ClientBaseUrl"];
            var apiKey = config.GetStringStrict("Close:ApiKey");
            string authHeaderName = config["Close:AuthHeaderName"] ?? "Authorization";
            string? authHeaderValueTemplate = config["Close:AuthHeaderValueTemplate"];
            string authHeaderValue = authHeaderValueTemplate is null
                ? CreateBasicHeader(apiKey)
                : authHeaderValueTemplate.Replace("{token}", apiKey, StringComparison.Ordinal);

            return new HttpClientOptions
            {
                BaseAddress = baseUrl is null ? _prodBaseAddress : new Uri(baseUrl),
                DefaultRequestHeaders = new Dictionary<string, string>
                {
                    {authHeaderName, authHeaderValue},
                }
            };
        }, cancellationToken);
    }

    private static string CreateBasicHeader(string apiKey)
    {
        const string prefix = "Basic ";
        int byteCount = checked(Encoding.UTF8.GetByteCount(apiKey) + 1);
        int length = checked(prefix.Length + (byteCount + 2) / 3 * 4);
        return string.Create(length, (apiKey, byteCount), static (destination, state) =>
        {
            prefix.AsSpan().CopyTo(destination);
            Span<byte> bytes = state.byteCount <= 256 ? stackalloc byte[state.byteCount] : new byte[state.byteCount];
            try
            {
                Encoding.UTF8.GetBytes(state.apiKey, bytes);
                bytes[^1] = (byte)':';
                Convert.TryToBase64Chars(bytes, destination[prefix.Length..], out _);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            }
        });
    }

    private string InitializeCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        string key = System.Buffers.Text.Base64Url.EncodeToString(bytes);
        return Interlocked.CompareExchange(ref _httpClientCacheKey, key, null) ?? key;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _httpClientCacheKey) is { } key)
            _httpClientCache.RemoveSync(key);
    }

    public ValueTask DisposeAsync()
    {
        return Volatile.Read(ref _httpClientCacheKey) is { } key ? _httpClientCache.Remove(key) : default;
    }
}
