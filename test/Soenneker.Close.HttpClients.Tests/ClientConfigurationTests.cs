using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.Close.HttpClients.Tests;

public sealed class ClientConfigurationTests
{
    [Test]
    public async Task CachedClientAndNewProviderUseIndependentSettings(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Close:ApiKey"] = "sample";

        await using var first = new CloseOpenApiHttpClient(cache, config);
        var original = await first.Get(cancellationToken);
        if (original.BaseAddress != new Uri("https://api.close.com/api/v1"))
            throw new InvalidOperationException("Unexpected initial endpoint.");
        if (original.DefaultRequestHeaders.GetValues("Authorization").Single() != "Basic c2FtcGxlOg==")
            throw new InvalidOperationException("Unexpected default header.");

        config["Close:ClientBaseUrl"] = "https://override.invalid/api/";
        config["Close:AuthHeaderName"] = "X-Example";
        config["Close:AuthHeaderValueTemplate"] = "key-{token}-{token}";
        if (!ReferenceEquals(original, await first.Get(cancellationToken)))
            throw new InvalidOperationException("The cached client changed.");

        await using var second = new CloseOpenApiHttpClient(cache, config);
        var client = await second.Get(cancellationToken);
        if (ReferenceEquals(original, client) || client.BaseAddress != new Uri("https://override.invalid/api/"))
            throw new InvalidOperationException("New provider did not use the configured endpoint.");
        if (client.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-sample-sample")
            throw new InvalidOperationException("Custom token substitution failed.");
    }

    [Test]
    public async Task BasicHeaderPreservesUtf8AcrossBufferSizes(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        foreach (int length in new[] { 1, 253, 254, 255, 256, 512 })
        {
            string token = new string('x', length) + "\u00e9";
            config["Close:ApiKey"] = token;
            await using var provider = new CloseOpenApiHttpClient(cache, config);
            var client = await provider.Get(cancellationToken);
            string expected = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(token + ":"));
            if (client.DefaultRequestHeaders.Authorization?.Parameter != expected)
                throw new InvalidOperationException("Incorrect Basic header encoding.");
        }
    }
}
