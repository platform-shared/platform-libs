using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.Shared.Testing;

/// <summary>
/// What a process's API document must say, so a client's types and the page a person reads come from it whole — the same
/// rules for every process:
/// <list type="bullet">
/// <item>the document's <c>info</c> — its title, version and description — and every tag described;</item>
/// <item>every operation under one tag, named by an operation id of its own in PascalCase (a client's function is named
/// by it), summed up by a short phrase — one line of at most 80 characters, a capital first, no final period — and each
/// of its parameters and its request body described;</item>
/// <item>a success, its JSON body a named type (a client's generator names it) — a body of another media type (an image)
/// is its own type — unless it has none (204, a redirect);</item>
/// <item>every error answer the platform's problem — a body carrying <c>errorCode</c> and <c>traceId</c> — naming the
/// codes it carries (<c>x-error-codes</c>, each <c>Area.Reason</c>); an operation that answers 401 names how a caller
/// proves itself (<c>security</c>);</item>
/// <item>every schema named by a type's name in PascalCase without the <c>Dto</c> suffix, it and each of its properties
/// described;</item>
/// <item>no description only repeating what it describes (<c>Price</c> of <c>price</c>, <c>List items</c> of
/// <c>ListItems</c>) — whether it says something more is left to review — nor naming a member by the C# signature a
/// <c>see cref</c> becomes in the document (<c>string? Order.Note</c>): a comment a document reads names a member as
/// code, <c>&lt;c&gt;</c>.</item>
/// </list>
/// A service's test reads its host's document and asserts <c>ProblemsOf(document).ShouldBeNone()</c>, and the codes its
/// domain may answer with <c>MissingAnswers</c>.
/// </summary>
public static partial class ApiDocumentChecks
{
    /// <summary>Where a process publishes its API document.</summary>
    public const string Path = "/openapi/v1.json";

    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";
    private const string SchemaReferencePrefix = "#/components/schemas/";
    private const string ErrorCodesExtension = "x-error-codes";
    private const int SummaryLength = 80;
    private const string NotDescribed = "not described";
    private const string RepeatsItsName = "description only repeats its name";
    private const string NamesASignature = "description names a member by its C# signature — <c> names it";

    private static readonly string[] ProblemMembers = ["errorCode", "traceId"];
    private static readonly string[] InfoParts = ["title", "version", "description"];
    private static readonly HashSet<string> Methods =
        new(["get", "put", "post", "delete", "options", "head", "patch", "trace"], StringComparer.Ordinal);
    private static readonly HashSet<string> Articles = new(["a", "an", "the"], StringComparer.Ordinal);

    /// <summary>The API document of a started host, from <see cref="Path"/>.</summary>
    public static async Task<JsonElement> ReadAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>(new Uri(Path, UriKind.Relative));

    /// <summary>
    /// Every way the document falls short, one line each naming what falls short — <c>info</c>, a tag, an operation by its
    /// method and path (and the answer, by its status), a schema — none for a whole one.
    /// </summary>
    public static IReadOnlyList<string> ProblemsOf(JsonElement document)
    {
        var operations = OperationsOf(document).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return
        [
            .. InfoProblems(document),
            .. TagProblems(document, operations),
            .. operations.SelectMany(operation => OperationProblems(operation, document, ids)),
            .. SchemaProblems(document)
        ];
    }

    /// <summary>
    /// The error codes each operation was expected to name and does not, one line each
    /// (<c>PUT /items/{id} 409: no Item.Locked</c>) — none when every one is there. An operation is named by its method and
    /// its path as the document writes them (<c>PUT /items/{id}</c>), each code with the status of its answer. For a
    /// service's test of the refusals its domain may answer: its codes' own constants, so a renamed code is seen.
    /// </summary>
    public static IReadOnlyList<string> MissingAnswers(
        JsonElement document, IReadOnlyDictionary<string, (int Status, string Code)[]> expected)
    {
        var paths = document.GetProperty("paths");
        return [.. expected.SelectMany(operation => operation.Value
            .Where(answer => !CodesOf(paths, operation.Key, answer.Status).Contains(answer.Code, StringComparer.Ordinal))
            .Select(answer => $"{operation.Key} {answer.Status.ToString(CultureInfo.InvariantCulture)}: no {answer.Code}"))];
    }

    // The codes an operation's answer of a status names; none when there is no such operation or answer.
    private static IEnumerable<string> CodesOf(JsonElement paths, string operation, int status)
    {
        var separator = operation.IndexOf(' ', StringComparison.Ordinal);
        var (method, path) = (operation[..separator], operation[(separator + 1)..]);
        var answer = status.ToString(CultureInfo.InvariantCulture);
        return paths.TryGetProperty(path, out var item)
            ? item.EnumerateObject()
                .Where(member => member.Name.Equals(method, StringComparison.OrdinalIgnoreCase))
                .Select(member => member.Value.GetProperty("responses"))
                .Where(answers => answers.TryGetProperty(answer, out _))
                .SelectMany(answers => ErrorCodes(answers.GetProperty(answer)))
            : [];
    }

    private static IEnumerable<Operation> OperationsOf(JsonElement document) =>
        document.GetProperty("paths").EnumerateObject().SelectMany(path => path.Value.EnumerateObject()
            .Where(member => Methods.Contains(member.Name))
            .Select(member => new Operation($"{member.Name.ToUpperInvariant()} {path.Name}", member.Value, path.Value)));

    private static IEnumerable<string> InfoProblems(JsonElement document)
    {
        var info = document.TryGetProperty("info", out var found) ? found : default;
        return InfoParts.Where(part => string.IsNullOrWhiteSpace(Text(info, part))).Select(part => $"info: no {part}");
    }

    // Each tag the document declares or an operation names, once.
    private static IEnumerable<string> TagProblems(JsonElement document, IReadOnlyList<Operation> operations)
    {
        var declared = document.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array
            ? tags.EnumerateArray().Select(tag => (Name: Text(tag, "name") ?? string.Empty, Description: Text(tag, "description"))).ToList()
            : [];
        var named = operations.SelectMany(operation => TagsOf(operation.Body));

        foreach (var tag in declared.Select(tag => tag.Name).Union(named, StringComparer.Ordinal))
        {
            if (Unsaid(declared.FirstOrDefault(entry => entry.Name == tag).Description, tag) is { } wrong)
            {
                yield return $"tag {tag}: {Said(wrong)}";
            }
        }
    }

    private static IEnumerable<string> OperationProblems(Operation operation, JsonElement document, HashSet<string> ids)
    {
        var (name, body) = (operation.Name, operation.Body);
        var tags = TagsOf(body).Count();
        if (tags != 1)
        {
            yield return tags == 0 ? $"{name}: no tag" : $"{name}: more than one tag";
        }

        var id = Text(body, "operationId");
        if (string.IsNullOrEmpty(id))
        {
            yield return $"{name}: no operation id";
        }
        else
        {
            if (!PascalCase().IsMatch(id))
            {
                yield return $"{name}: the operation id {id} is not PascalCase";
            }

            if (!ids.Add(id))
            {
                yield return $"{name}: the operation id {id} is another operation's too";
            }
        }

        var summary = Text(body, "summary");
        if (string.IsNullOrWhiteSpace(summary))
        {
            yield return $"{name}: no summary";
        }
        else if (!IsAShortPhrase(summary))
        {
            yield return $"{name}: the summary is not a short phrase — one line of at most {SummaryLength} characters, a capital first, no final period";
        }
        else if (id is not null && OnlyRepeats(summary, id))
        {
            yield return $"{name}: the summary only repeats the operation id";
        }

        if (Text(body, "description") is { } description && Signature().IsMatch(description))
        {
            yield return $"{name}: its {NamesASignature}";
        }

        foreach (var parameter in ParametersOf(operation.Item).Concat(ParametersOf(body)))
        {
            if (Unsaid(Text(parameter, "description"), Text(parameter, "name") ?? string.Empty) is { } wrong)
            {
                yield return $"{name}: the {Text(parameter, "in")} parameter {Text(parameter, "name")}{Of(wrong)}";
            }
        }

        if (body.TryGetProperty("requestBody", out var request) && string.IsNullOrWhiteSpace(Text(request, "description")))
        {
            yield return $"{name}: the request body is not described";
        }

        foreach (var problem in AnswerProblems(operation, document))
        {
            yield return problem;
        }
    }

    private static IEnumerable<string> AnswerProblems(Operation operation, JsonElement document)
    {
        var name = operation.Name;
        var answers = operation.Body.TryGetProperty("responses", out var responses)
            ? [.. responses.EnumerateObject()]
            : new List<JsonProperty>();

        if (!answers.Any(answer => Status(answer) is >= 200 and < 400))
        {
            yield return $"{name}: no success answer";
        }

        foreach (var answer in answers)
        {
            if (WhatIsWrongWith(document, answer) is { } wrong)
            {
                yield return $"{name} {answer.Name}: {wrong}";
            }

            if (Status(answer) < 400)
            {
                continue;
            }

            var codes = ErrorCodes(answer.Value).ToList();
            if (codes.Count == 0)
            {
                yield return $"{name} {answer.Name}: names no error code";
            }

            foreach (var code in codes.Where(code => !ErrorCode().IsMatch(code)))
            {
                yield return $"{name} {answer.Name}: the code {code} is not Area.Reason";
            }
        }

        if (answers.Any(answer => Status(answer) == 401) && !AsksForProof(operation.Body) && !AsksForProof(document))
        {
            yield return $"{name}: answers 401 yet names no security requirement";
        }
    }

    private static IEnumerable<string> SchemaProblems(JsonElement document)
    {
        if (!document.TryGetProperty("components", out var components) || !components.TryGetProperty("schemas", out var schemas))
        {
            yield break;
        }

        foreach (var schema in schemas.EnumerateObject())
        {
            if (!PascalCase().IsMatch(schema.Name) || schema.Name.EndsWith("Dto", StringComparison.Ordinal))
            {
                yield return $"schema {schema.Name}: not a PascalCase type's name without the Dto suffix";
            }

            if (Unsaid(Text(schema.Value, "description"), schema.Name) is { } wrong)
            {
                yield return $"schema {schema.Name}: {Said(wrong)}";
            }

            if (schema.Value.ValueKind != JsonValueKind.Object
                || !schema.Value.TryGetProperty("properties", out var properties)
                || properties.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var property in properties.EnumerateObject())
            {
                if (Unsaid(Text(property.Value, "description"), property.Name) is { } unsaid)
                {
                    yield return $"schema {schema.Name}: the property {property.Name}{Of(unsaid)}";
                }
            }
        }
    }

    // What is wrong with the description of a thing so named — it has none, it only repeats the name, it names a member
    // by the signature the generator writes for a <see cref> — or nothing.
    private static string? Unsaid(string? description, string name) =>
        string.IsNullOrWhiteSpace(description) ? NotDescribed
        : OnlyRepeats(description, name) ? RepeatsItsName
        : Signature().IsMatch(description) ? NamesASignature
        : null;

    // Said of a thing itself ("schema Item: not described", "…: its description only …") and of a member of it ("the
    // property price is not described", "the property price's description only …").
    private static string Said(string wrong) => wrong == NotDescribed ? wrong : $"its {wrong}";

    private static string Of(string wrong) => wrong == NotDescribed ? $" is {wrong}" : $"'s {wrong}";

    // The same words, whatever their case and form (an article first aside): "The price." of price, "List items" of ListItems.
    private static bool OnlyRepeats(string description, string name) => WordsOf(description).SequenceEqual(WordsOf(name));

    private static List<string> WordsOf(string text)
    {
        var words = Word().Matches(text).Select(word => word.Value.ToLowerInvariant()).ToList();
        return words.Count > 1 && Articles.Contains(words[0]) ? words[1..] : words;
    }

    private static bool IsAShortPhrase(string summary) =>
        summary.Length <= SummaryLength
        && char.IsUpper(summary[0])
        && !summary.Contains('\n', StringComparison.Ordinal)
        && !summary.Contains('\r', StringComparison.Ordinal)
        && !summary.EndsWith('.');

    // A requirement naming at least one scheme; an empty one lets an anonymous caller through.
    private static bool AsksForProof(JsonElement element) =>
        element.TryGetProperty("security", out var security)
        && security.ValueKind == JsonValueKind.Array
        && security.EnumerateArray().Any(requirement => requirement.ValueKind == JsonValueKind.Object && requirement.EnumerateObject().Any());

    private static IEnumerable<string> TagsOf(JsonElement operation) =>
        operation.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array
            ? tags.EnumerateArray().Select(tag => tag.GetString() ?? string.Empty)
            : [];

    private static IEnumerable<JsonElement> ParametersOf(JsonElement element) =>
        element.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array
            ? parameters.EnumerateArray()
            : [];

    // The codes an error answer names for a client's generator; none when it names none.
    private static IEnumerable<string> ErrorCodes(JsonElement answer) =>
        answer.TryGetProperty(ErrorCodesExtension, out var codes) && codes.ValueKind == JsonValueKind.Array
            ? codes.EnumerateArray().Select(code => code.GetString() ?? string.Empty)
            : [];

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int Status(JsonProperty answer) =>
        int.TryParse(answer.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var status) ? status : 0;

    private static string? WhatIsWrongWith(JsonElement document, JsonProperty answer)
    {
        var status = Status(answer);
        if (status >= 400)
        {
            return Schema(answer.Value, ProblemJson) is { } problem && IsThePlatformsProblem(document, problem)
                ? null
                : "not the platform's problem";
        }

        if (status is 204 or >= 300)
        {
            return null;
        }

        // JSON is a named type; another media type (an image) is a body of its own type, taken as it comes.
        if (!answer.Value.TryGetProperty("content", out var content) || !content.EnumerateObject().Any())
        {
            return "a success that names no body — 204 says there is none";
        }

        return content.TryGetProperty(Json, out _) && (Schema(answer.Value, Json) is not { } body || !IsNamed(body))
            ? "a body of no named type"
            : null;
    }

    private static JsonElement? Schema(JsonElement answer, string mediaType) =>
        answer.TryGetProperty("content", out var content)
        && content.TryGetProperty(mediaType, out var media)
        && media.TryGetProperty("schema", out var schema)
            ? schema
            : null;

    // A reference to a component, or a list of them.
    private static bool IsNamed(JsonElement schema) =>
        schema.TryGetProperty("$ref", out _)
        || (schema.TryGetProperty("items", out var items) && items.TryGetProperty("$ref", out _));

    private static bool IsThePlatformsProblem(JsonElement document, JsonElement schema)
    {
        var resolved = schema.TryGetProperty("$ref", out var reference)
            && reference.GetString() is { } target
            && target.StartsWith(SchemaReferencePrefix, StringComparison.Ordinal)
            ? document.GetProperty("components").GetProperty("schemas").GetProperty(target[SchemaReferencePrefix.Length..])
            : schema;

        return resolved.TryGetProperty("properties", out var properties)
            && ProblemMembers.All(member => properties.TryGetProperty(member, out _));
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex PascalCase();

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*\.[A-Z][A-Za-z0-9]*$")]
    private static partial Regex ErrorCode();

    // A word of a name or a text: a run of capitals (an acronym), a word with its capital, a run of digits.
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex Word();

    // A member as the generator writes a <see cref> to it — its type (a built-in or a framework's value type, perhaps
    // nullable or an array, or a generic, its angle brackets escaped), then its owner and its name: "string? Order.Note",
    // "bool CursorPage&lt;T&gt;.HasMore". A custom type's name before a dotted one reads as prose and is not taken.
    [GeneratedRegex(@"(?:\b(?:string|bool|byte|short|int|long|float|double|decimal|char|object|Guid|DateTime|DateTimeOffset|DateOnly|TimeOnly|TimeSpan)|\w&gt;)(?:\[\])?\??\s[A-Z]\w*(?:&lt;[\w, ]+&gt;)?\.[A-Z]\w*")]
    private static partial Regex Signature();

    // An operation of the document: its name (its method and path), its body and the path item it belongs to.
    private sealed record Operation(string Name, JsonElement Body, JsonElement Item);
}
