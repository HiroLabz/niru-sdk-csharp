using System.Net;
using System.Reflection;
using System.Text;
using Hiro.Agent;

namespace Hiro.Agent.Tests;

/// <summary>Marks a test: a public static method returning void or Task, with no parameters.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

internal sealed class AssertionException(string message) : Exception(message);

internal static class Assert
{
    public static void True(bool condition, string what)
    {
        if (!condition)
        {
            throw new AssertionException(what);
        }
    }

    public static void Equal<T>(T expected, T actual, string? what = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new AssertionException($"{what ?? "value"}: expected <{expected}>, got <{actual}>");
        }
    }

    public static T Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            throw new AssertionException($"expected {typeof(T).Name}, got {other.GetType().Name}: {other.Message}");
        }

        throw new AssertionException($"expected {typeof(T).Name}, nothing was thrown");
    }

    public static async Task<T> ThrowsAsync<T>(Func<Task> action)
        where T : Exception
    {
        try
        {
            await action();
        }
        catch (T expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            throw new AssertionException($"expected {typeof(T).Name}, got {other.GetType().Name}: {other.Message}");
        }

        throw new AssertionException($"expected {typeof(T).Name}, nothing was thrown");
    }
}

/// <summary>One request as the fake network saw it.</summary>
internal sealed record Sent(string Method, string PathAndQuery, Dictionary<string, string> Headers, byte[] Body)
{
    public string Path => PathAndQuery.Split('?')[0];

    public string BodyText => Encoding.UTF8.GetString(Body);

    public string? Query(string name)
    {
        var parts = PathAndQuery.Split('?', 2);
        if (parts.Length < 2)
        {
            return null;
        }

        foreach (var pair in parts[1].Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (Uri.UnescapeDataString(kv[0]) == name)
            {
                return Uri.UnescapeDataString(kv.Length > 1 ? kv[1] : "");
            }
        }

        return null;
    }
}

/// <summary>A fake network: records every request and answers with <see cref="Respond"/>.</summary>
internal sealed class FakeHandler : HttpMessageHandler
{
    public List<Sent> Requests { get; } = new();

    public Func<Sent, HttpResponseMessage> Respond { get; set; } = _ => Json(200, "{}");

    public static HttpResponseMessage Json(int status, string json, Dictionary<string, string>? headers = null)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers ?? new())
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    public static HttpResponseMessage Empty(int status) => new((HttpStatusCode)status) { Content = new ByteArrayContent([]) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            headers[header.Key] = string.Join(", ", header.Value);
        }

        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
            {
                headers[header.Key] = string.Join(", ", header.Value);
            }
        }

        var sent = new Sent(request.Method.Method, request.RequestUri!.PathAndQuery, headers, body);
        Requests.Add(sent);
        return Respond(sent);
    }
}

internal static class Fixtures
{
    public const string Base = "https://agent.example.com";
    public const string Key = "hak_test_0123456789";
    public const string Secret = "whsec_test_0123456789abcdef";
    public const string Token = "dlg-delegated-token-abcdefghijklmnop";

    public static readonly List<TimeSpan> Waits = new();

    /// <summary>A client on a fake network, with retries that do not actually sleep.</summary>
    public static (HiroAgent Agent, FakeHandler Network) Client(int maxRetries = 2, TimeSpan? timeout = null)
    {
        var network = new FakeHandler();
        var agent = new HiroAgent(Key, Base, new HiroAgentOptions
        {
            WebhookSecret = Secret,
            HttpHandler = network,
            MaxRetries = maxRetries,
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
            Delay = (wait, _) =>
            {
                Waits.Add(wait);
                return Task.CompletedTask;
            },
        });
        return (agent, network);
    }

    /// <summary>The repository root: the folder holding <c>coverage.json</c>.</summary>
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "coverage.json")))
            {
                dir = dir.Parent;
            }

            return dir?.FullName ?? throw new InvalidOperationException("coverage.json not found above the test binary.");
        }
    }
}

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var filter = args.FirstOrDefault();
        var tests = typeof(Program).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(method => method.GetCustomAttribute<TestAttribute>() is not null)
            .Where(method => filter is null || $"{method.DeclaringType!.Name}.{method.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(method => method.DeclaringType!.Name).ThenBy(method => method.Name)
            .ToList();
        var failed = 0;
        foreach (var test in tests)
        {
            var name = $"{test.DeclaringType!.Name}.{test.Name}";
            try
            {
                if (test.Invoke(null, null) is Task task)
                {
                    await task;
                }

                Console.WriteLine($"  pass  {name}");
            }
            catch (Exception error)
            {
                var cause = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
                failed++;
                Console.WriteLine($"  FAIL  {name}: {cause.GetType().Name}: {cause.Message}");
            }
        }

        Console.WriteLine($"{tests.Count - failed} passed, {failed} failed.");
        return failed == 0 && tests.Count > 0 ? 0 : 1;
    }
}
