using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using NUnit.Framework;
using Platform.Shared.Kernel.Paging;
using Platform.Shared.Security;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The API document names every answer of a route: the success's type, and each error answer as the platform's problem —
/// those the route declares and those the platform gives a route by what it is (it binds a value, requires a caller, more
/// than a caller, takes a body, is counted by the limiter, reaches a dependency). The platform's own routes are typed. A
/// sample host's document, described as a process describes its own, passes every check a process's test runs.
/// </summary>
[TestFixture]
public sealed class ApiDocumentTests
{
    /// <summary>An item of the sample host.</summary>
    /// <param name="Id">The item's id.</param>
    /// <param name="Name">The item's name, as its owner gave it.</param>
    public sealed record SampleItem(Guid Id, string Name);

    /// <summary>An item to add to the sample host.</summary>
    /// <param name="Name">The name it is to have; a taken one is refused.</param>
    public sealed record NewSampleItem(string Name);

    /// <summary>An item of the sample host, described as a process describes the records it answers.</summary>
    /// <param name="Id">The item's id.</param>
    /// <param name="Name">The item's name, as its owner gave it.</param>
    public sealed record DescribedItem(Guid Id, string Name);

    /// <summary>A shape of a sample thing.</summary>
    public enum SampleShape
    {
        /// <summary>A round one.</summary>
        Round,

        /// <summary>A square one.</summary>
        Square
    }

    /// <summary>A thing, named as a service names the records it answers.</summary>
    /// <param name="Id">The thing's id.</param>
    /// <param name="Shape">Its shape.</param>
    public sealed record SampleThingDto(Guid Id, SampleShape Shape);

    /// <summary>A size of a sample box: <c>Small</c> or <c>Large</c>.</summary>
    public enum SampleSize
    {
        Small,
        Large
    }

    /// <summary>A box of the sample host, its members records of their own.</summary>
    /// <param name="Label">The item the box is labelled with.</param>
    /// <param name="Inside">The item in the box; null when the box is empty.</param>
    /// <param name="Shape">The box's shape; null when it has none yet.</param>
    /// <param name="Size">The box's size; null when nobody measured it.</param>
    /// <param name="Contents">What the box holds, in whatever shape its owner gave it.</param>
    /// <param name="Note">A note on the box, in any shape; null without one.</param>
    public sealed record SampleBox(
        SampleItem Label, SampleItem? Inside, SampleShape? Shape, SampleSize? Size, JsonElement Contents, JsonElement? Note);

    private const string SampleTitle = "Sample service";
    private const string SampleDescription = "The sample host's own API.";
    private const string SampleTag = "Items";
    private const string SampleTagHolds = "The sample's items.";
    private const string BearerScheme = "Bearer";
    private const string PictureType = "image/webp";
    private const string SampleProof = "SampleProof";

    private WebApplication _app = null!;
    private JsonElement _document;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true",
            ["RateLimiting:PermitLimit"] = "100",
            ["RateLimiting:WindowSeconds"] = "60",
            ["RateLimiting:ReadPermitLimit"] = "100",
            ["RateLimiting:ReadWindowSeconds"] = "60"
        });
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument(
            SampleTitle, SampleDescription, new Dictionary<string, string> { [SampleTag] = SampleTagHolds }));
        builder.Services.AddPlatformRateLimiting(builder.Configuration);
        builder.Services.AddAuthentication(NoCredentialsHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, NoCredentialsHandler>(NoCredentialsHandler.SchemeName, null)
            .AddScheme<AuthenticationSchemeOptions, NoCredentialsHandler>(BearerScheme, null);
        builder.Services.AddSingleton(new PlatformApiSecurity(
            SampleProof, new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = "X-Sample" }));
        builder.Services.AddPlatformAuthorization();

        _app = builder.Build();
        _app.UsePlatformWeb();
        _app.MapPlatformOpenApi();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapPlatformVersion("sample");

        // A handler's comments describe its operation, as a process's do; a lambda's route says it by its metadata.
        var items = _app.MapGroup(string.Empty).WithTags(SampleTag);
        items.MapGet("/items/{id:guid}", SampleEndpoints.GetSampleItem)
            .WithName(nameof(SampleEndpoints.GetSampleItem))
            .ProducesError(StatusCodes.Status404NotFound, "Sample.NotFound");
        items.MapGet("/items/{id:guid}/picture", SampleEndpoints.GetSampleItemPicture)
            .WithName(nameof(SampleEndpoints.GetSampleItemPicture))
            .Produces<Stream>(StatusCodes.Status200OK, PictureType);
        items.MapPost("/items", SampleEndpoints.AddSampleItem)
            .WithName(nameof(SampleEndpoints.AddSampleItem))
            .ProducesError(StatusCodes.Status409Conflict, SampleEndpoints.NameTaken, PlatformErrorCodes.Conflict);
        items.MapGet("/admin/items", (HttpContext http) => Result.Success().ToResponse(http))
            .WithName("CheckTheItems")
            .WithSummary("Check the items as an admin")
            .RequireAuthorization(policy => policy.RequireClaim("scope", "sample.admin"))
            .ProducesError(StatusCodes.Status403Forbidden, "Sample.Protected");
        items.MapGet("/api/items", (int? limit, HttpContext http) => Result.Success().ToResponse(http))
            .WithName("CountItems")
            .WithSummary("Count the items through the API")
            .AllowAnonymous();
        items.MapGet("/described/{id:guid}", SampleEndpoints.GetDescribedItem)
            .WithName(nameof(SampleEndpoints.GetDescribedItem));
        items.MapGet("/things", SampleEndpoints.ListThings)
            .WithName(nameof(SampleEndpoints.ListThings));
        items.MapGet("/boxes/{id:guid}", SampleEndpoints.GetSampleBox)
            .WithName(nameof(SampleEndpoints.GetSampleBox));
        items.MapGet("/registry", () => TypedResults.Ok(PageResult<SampleItem>.Create([], 0, 1, 25)))
            .WithName("ReadTheRegistry")
            .WithSummary("Read the first page of the registry");
        items.MapGet("/feed", (int limit = ListLimits.DefaultLimit, string? before = null, string? after = null, string? sort = null) =>
                TypedResults.Ok(new CursorPage<SampleItem>([], null, false)))
            .WithName("ReadTheFeed")
            .WithSummary("Read a page of the feed");
        items.MapGet("/table", (int page = 1, int pageSize = ListLimits.DefaultPageSize, string? sort = null) =>
                TypedResults.Ok(PageResult<SampleItem>.Create([], 0, page, pageSize)))
            .WithName("ReadTheTable")
            .WithSummary("Read a page of the table");

        await _app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
        _document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _app.DisposeAsync();

    [TestCase("get", "/items/{id}", new[] { "200", "401", "404", "503" })]
    [TestCase("post", "/items", new[] { "204", "400", "401", "409", "413", "415", "503" })]
    [TestCase("get", "/admin/items", new[] { "204", "401", "403", "503" })]
    [TestCase("get", "/api/items", new[] { "204", "400", "429", "503" })]
    [TestCase("get", "/health", new[] { "200" })]
    [TestCase("get", "/ready", new[] { "200", "503" })]
    [TestCase("get", "/version", new[] { "200" })]
    public void AnOperation_ShouldNameEveryAnswerItMayGive(string method, string path, string[] statuses)
    {
        Responses(method, path).EnumerateObject().Select(response => response.Name).Should().Equal(statuses);
    }

    [TestCase("get", "/items/{id}", "401", new[] { "General.Unauthorized" })]
    [TestCase("get", "/items/{id}", "503", new[] { "General.ServiceUnavailable" })]
    [TestCase("post", "/items", "400", new[] { "General.Validation", "General.BadRequest" })]
    [TestCase("post", "/items", "413", new[] { "General.PayloadTooLarge" })]
    [TestCase("post", "/items", "415", new[] { "General.UnsupportedMediaType" })]
    [TestCase("get", "/items/{id}", "404", new[] { "Sample.NotFound" })]
    [TestCase("post", "/items", "409", new[] { "Sample.NameTaken", PlatformErrorCodes.Conflict })]
    [TestCase("get", "/admin/items", "403", new[] { "Sample.Protected", "General.Forbidden" })]
    [TestCase("get", "/api/items", "429", new[] { "General.TooManyRequests" })]
    public void AnErrorAnswer_ShouldNameTheCodesItCarries(string method, string path, string status, string[] codes)
    {
        var answer = Responses(method, path).GetProperty(status);

        answer.TryGetProperty("x-error-codes", out var named).Should().BeTrue("a client branches on the code, not the status");
        named.EnumerateArray().Select(code => code.GetString()).Should().Equal(codes);
        Text(answer, "description").Should().Contain($"`{codes[0]}`");
    }

    [TestCase("get", "/items/{id}", nameof(SampleItem))]
    [TestCase("get", "/health", nameof(LivenessReport))]
    [TestCase("get", "/ready", nameof(ReadinessReport))]
    [TestCase("get", "/version", nameof(PlatformVersionInfo))]
    public void ASuccess_ShouldNameItsType(string method, string path, string schema)
    {
        SchemaOf(Responses(method, path).GetProperty("200"), "application/json").Should().Be(schema);
    }

    [Test]
    public void EveryErrorAnswer_ShouldBeThePlatformsProblem()
    {
        var errors = _document.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Operation: operation)))
            .SelectMany(entry => entry.Operation.Value.GetProperty("responses").EnumerateObject()
                .Where(response => int.Parse(response.Name, System.Globalization.CultureInfo.InvariantCulture) >= 400)
                .Select(response => (Answer: $"{entry.Operation.Name} {entry.Path} {response.Name}", response.Value)))
            .ToList();

        errors.Should().NotBeEmpty();
        errors.Where(error => SchemaOf(error.Value, "application/problem+json") != nameof(PlatformProblemDetails))
            .Select(error => error.Answer)
            .ShouldBeNone();
    }

    [Test]
    public void ThePlatformsProblem_ShouldNameItsMembers_AndItsEntriesByTheirOwnSchema()
    {
        var schemas = _document.GetProperty("components").GetProperty("schemas");
        var properties = schemas.GetProperty(nameof(PlatformProblemDetails)).GetProperty("properties");

        properties.EnumerateObject().Select(property => property.Name).Should()
            .BeEquivalentTo("type", "title", "status", "errorCode", "traceId", "params", "errors");
        properties.GetProperty("errors").GetProperty("items").GetProperty("$ref").GetString()
            .Should().EndWith($"/{nameof(ProblemError)}");
        schemas.GetProperty(nameof(ProblemError)).GetProperty("properties").EnumerateObject()
            .Select(property => property.Name).Should().BeEquivalentTo("field", "code", "message", "params");
    }

    [Test]
    public void ANumber_ShouldBeAnInteger_NotAString()
    {
        var status = _document.GetProperty("components").GetProperty("schemas")
            .GetProperty(nameof(PlatformProblemDetails)).GetProperty("properties").GetProperty("status");

        status.GetProperty("type").GetString().Should().Be("integer", "a client's type of it is a number");
        status.TryGetProperty("pattern", out _).Should().BeFalse();
    }

    [Test]
    public void TheDocument_ShouldPassTheChecksAServiceRunsOnItsOwn()
    {
        ApiDocumentChecks.ProblemsOf(_document).ShouldBeNone();
    }

    [Test]
    public void AHandlersComments_ShouldDescribeItsOperation()
    {
        var operation = _document.GetProperty("paths").GetProperty("/described/{id}").GetProperty("get");

        operation.TryGetProperty("summary", out var summary).Should().BeTrue("the handler's <summary> is the operation's");
        summary.GetString().Should().Be("Read one described item");
        operation.GetProperty("description").GetString().Should().Be("An item that does not exist is answered 404.");
        operation.GetProperty("parameters")[0].GetProperty("description").GetString().Should().Be("The item's id.");
    }

    [Test]
    public void ARecordsComments_ShouldDescribeItsSchema()
    {
        var schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(nameof(DescribedItem));

        schema.TryGetProperty("description", out var description).Should().BeTrue("the record's <summary> is its schema's");
        description.GetString().Should().StartWith("An item of the sample host");
        schema.GetProperty("properties").GetProperty("name").GetProperty("description").GetString()
            .Should().Be("The item's name, as its owner gave it.");
    }

    [Test]
    public void ThePlatformsTypes_ShouldKeepTheirDescriptions()
    {
        var schemas = _document.GetProperty("components").GetProperty("schemas");

        schemas.GetProperty(nameof(ProblemError)).TryGetProperty("description", out _).Should().BeTrue();
        schemas.GetProperty(nameof(PlatformProblemDetails)).GetProperty("properties").GetProperty("errorCode")
            .TryGetProperty("description", out _).Should().BeTrue();
    }

    [TestCase("/health", "GetLiveness")]
    [TestCase("/ready", "GetReadiness")]
    [TestCase("/version", "GetVersion")]
    public void APlatformsRoute_ShouldBeNamedAndDescribed_UnderThePlatformsTag(string path, string name)
    {
        var operation = _document.GetProperty("paths").GetProperty(path).GetProperty("get");

        Text(operation, "operationId").Should().Be(name);
        Text(operation, "summary").Should().NotBeNullOrEmpty();
        Text(operation, "description").Should().NotBeNullOrEmpty();
        operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).Should().Equal(PlatformApiTags.Platform);
    }

    [Test]
    public void ThePlatformsTag_ShouldBeDescribed() =>
        _document.GetProperty("tags").EnumerateArray()
            .Where(tag => Text(tag, "name") == PlatformApiTags.Platform)
            .Select(tag => Text(tag, "description"))
            .Should().ContainSingle().Which.Should().NotBeNullOrEmpty();

    [Test]
    public void TheWaysACallerProvesItself_ShouldBeDeclared_ABearerTokenWhereTheProcessTakesOne()
    {
        var schemes = _document.GetProperty("components").GetProperty("securitySchemes");

        Text(schemes.GetProperty(BearerScheme), "type").Should().Be("http");
        Text(schemes.GetProperty(BearerScheme), "scheme").Should().Be("bearer");
        Text(schemes.GetProperty(SampleProof), "type").Should().Be("apiKey");
    }

    [TestCase("get", "/items/{id}", true)]
    [TestCase("get", "/admin/items", true)]
    [TestCase("get", "/api/items", false)]
    [TestCase("get", "/health", false)]
    public void AnOperation_ShouldAskForEveryProof_OnlyWhereItRequiresACaller(string method, string path, bool requires)
    {
        var operation = _document.GetProperty("paths").GetProperty(path).GetProperty(method);
        var asked = operation.TryGetProperty("security", out var security)
            ? security.EnumerateArray().SelectMany(requirement => requirement.EnumerateObject().Select(scheme => scheme.Name)).ToList()
            : [];

        if (requires)
        {
            asked.Should().BeEquivalentTo(BearerScheme, SampleProof);
        }
        else
        {
            asked.Should().BeEmpty();
        }
    }

    [TestCase("/feed", new[] { "limit", "before", "after", "sort" })]
    [TestCase("/table", new[] { "page", "pageSize", "sort" })]
    public void AListsQuery_ShouldBeItsValues_EachDescribed(string path, string[] names)
    {
        var parameters = _document.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("parameters")
            .EnumerateArray().ToList();

        parameters.Select(parameter => Text(parameter, "name")).Should().Equal(names);
        parameters.Where(parameter => string.IsNullOrEmpty(Text(parameter, "description")))
            .Select(parameter => Text(parameter, "name") ?? "a parameter without a name").ShouldBeNone();
    }

    [TestCase("/feed", "limit", 1, ListLimits.MaxLimit, ListLimits.DefaultLimit)]
    [TestCase("/table", "pageSize", 1, ListLimits.MaxLimit, ListLimits.DefaultPageSize)]
    public void AListsSize_ShouldNameItsBounds_AndItsDefault(string path, string name, int minimum, int maximum, int fallback)
    {
        var schema = _document.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("parameters")
            .EnumerateArray().Single(parameter => Text(parameter, "name") == name).GetProperty("schema");

        schema.GetProperty("minimum").GetInt32().Should().Be(minimum);
        schema.GetProperty("maximum").GetInt32().Should().Be(maximum);
        schema.GetProperty("default").GetInt32().Should().Be(fallback);
    }

    [Test]
    public void TheDocumentsInfo_ShouldNameTheProcess_ItsVersion_AndWhatItServes()
    {
        var info = _document.GetProperty("info");

        Text(info, "title").Should().Be(SampleTitle);
        Text(info, "description").Should().Be(SampleDescription);
        Text(info, "version").Should().Be(
            PlatformVersionInfo.FromAssembly(System.Reflection.Assembly.GetEntryAssembly()!, null, string.Empty).Version);
    }

    [Test]
    public void AProcesssTag_ShouldBeDescribedAsTheProcessSays() =>
        _document.GetProperty("tags").EnumerateArray()
            .Where(tag => Text(tag, "name") == SampleTag)
            .Select(tag => Text(tag, "description"))
            .Should().ContainSingle().Which.Should().Be(SampleTagHolds);

    [TestCase("CursorPageOfSampleThing", new[] { "previousCursor" })]
    [TestCase("PageResultOfSampleItem", new string[0])]
    public void APagesMembers_ShouldBeRequired_ButThoseWithADefault(string schemaName, string[] optional)
    {
        var schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        var members = schema.GetProperty("properties").EnumerateObject().Select(property => property.Name);
        var required = schema.TryGetProperty("required", out var names)
            ? names.EnumerateArray().Select(name => name.GetString()!).ToList()
            : [];

        required.Should().BeEquivalentTo(members.Except(optional), "a client's type takes a member the platform always writes as present");
    }

    [Test]
    public void ASchemasName_ShouldBeItsTypes_WithoutTheDtoSuffix()
    {
        var names = _document.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Select(schema => schema.Name).ToList();

        names.Should().Contain("SampleThing").And.Contain("CursorPageOfSampleThing");
        names.Where(name => name.Contains("Dto", StringComparison.Ordinal)).ShouldBeNone();
    }

    [Test]
    public void AnEnumInAQuery_ShouldReferToItsEnumsOwnSchema()
    {
        var parameter = _document.GetProperty("paths").GetProperty("/things").GetProperty("get")
            .GetProperty("parameters")[0];

        parameter.GetProperty("schema").GetProperty("$ref").GetString().Should().EndWith($"/{nameof(SampleShape)}");
        _document.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Select(schema => schema.Name).Where(name => name.StartsWith("EnumName", StringComparison.Ordinal)).ShouldBeNone();
    }

    [Test]
    public void ATypeMetOnlyWhereItMayBeNull_ShouldKeepItsDescription()
    {
        var schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(nameof(SampleSize));

        Text(schema, "description").Should().NotBeNullOrEmpty($"the enum's <summary> describes it; the schema is {JsonSerializer.Serialize(schema)}");
    }

    [Test]
    public void AJsonValueOfAnyShape_ShouldBeNoSchemaOfItsOwn_ButItsMembersPlace()
    {
        var schemas = _document.GetProperty("components").GetProperty("schemas");
        var members = schemas.GetProperty(nameof(SampleBox)).GetProperty("properties");

        schemas.TryGetProperty(nameof(JsonElement), out _).Should().BeFalse("a value of any shape says nothing a member's place does not");
        foreach (var member in new[] { "contents", "note" })
        {
            Text(members.GetProperty(member), "description").Should().NotBeNullOrEmpty(
                $"its <param> describes it; the member is {JsonSerializer.Serialize(members.GetProperty(member))}");
        }
    }

    [TestCase("label")]
    [TestCase("inside")]
    [TestCase("shape")]
    [TestCase("size")]
    public void AMemberOfAnotherSchema_ShouldKeepItsDescription_NullOrNot(string member)
    {
        var property = _document.GetProperty("components").GetProperty("schemas").GetProperty(nameof(SampleBox))
            .GetProperty("properties").GetProperty(member);

        var said = Text(property, "description");

        said.Should().NotBeNullOrEmpty($"the record's <param> describes it; the member is {JsonSerializer.Serialize(property)}");
        if (property.TryGetProperty("oneOf", out var choice))
        {
            choice.EnumerateArray().Select(branch => Text(branch, "description")).Should()
                .NotContain(said, "a member is described once, at the member");
        }
    }

    [Test]
    public void ABodyOfBytes_ShouldBeDescribed_ThoughNoCommentOfTheProcessCan()
    {
        var reference = Responses("get", "/items/{id}/picture").GetProperty("200").GetProperty("content")
            .GetProperty(PictureType).GetProperty("schema").GetProperty("$ref").GetString()!;
        var schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(reference.Split('/')[^1]);

        Text(schema, "format").Should().Be("binary");
        Text(schema, "description").Should().NotBeNullOrEmpty("the framework's type of bytes has no comment to describe it");
    }

    [Test]
    public async Task TwoTypesOfOneName_ShouldFailTheDocument()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true"
        });
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument(
            SampleTitle, SampleDescription, new Dictionary<string, string> { [SampleTag] = SampleTagHolds }));
        await using var app = builder.Build();
        app.UsePlatformWeb();
        app.MapPlatformOpenApi();
        app.MapGet("/one", () => TypedResults.Ok(new SampleThingDto(Guid.Empty, SampleShape.Round)));
        app.MapGet("/other", () => TypedResults.Ok(new Other.SampleThing("other")));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var response = await client.GetAsync("/openapi/v1.json");

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.InternalServerError, "the document would merge two types");
    }

    [Test]
    public void TheFrameworksOwnProblem_ShouldNotBeAmongTheSchemas()
    {
        _document.GetProperty("components").GetProperty("schemas").TryGetProperty("ProblemDetails", out _)
            .Should().BeFalse("every error answer is the platform's problem");
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.GetString() : null;

    private JsonElement Responses(string method, string path) =>
        _document.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses");

    // The component a response's content of this media type refers to, or what stands there instead.
    private static string SchemaOf(JsonElement response, string mediaType) =>
        response.TryGetProperty("content", out var content) && content.TryGetProperty(mediaType, out var media)
            ? media.GetProperty("schema").TryGetProperty("$ref", out var reference)
                ? reference.GetString()!.Split('/')[^1]
                : media.GetProperty("schema").GetRawText()
            : $"no {mediaType} content";

    /// <summary>A type whose name, its Dto suffix taken off, is another's.</summary>
    internal static class Other
    {
        /// <summary>Another thing of the same name.</summary>
        /// <param name="Label">Its label.</param>
        public sealed record SampleThing(string Label);
    }

    /// <summary>The routes of the sample host whose handlers are described as a process describes its own.</summary>
    internal static class SampleEndpoints
    {
        /// <summary>The code of a name another item holds.</summary>
        internal const string NameTaken = "Sample.NameTaken";

        private const string TakenName = "taken";

        /// <summary>Read one item</summary>
        /// <param name="id">The id of the item to read.</param>
        internal static Results<Ok<SampleItem>, ProblemHttpResult> GetSampleItem(Guid id, HttpContext http) =>
            Result<SampleItem>.Success(new SampleItem(id, "sample")).ToResponse(http);

        /// <summary>Read the picture of an item</summary>
        /// <param name="id">The id of the item whose picture to read.</param>
        internal static FileContentHttpResult GetSampleItemPicture(Guid id) => TypedResults.Bytes(id.ToByteArray(), PictureType);

        /// <summary>Add an item</summary>
        /// <param name="item">The item to add.</param>
        internal static Results<NoContent, ProblemHttpResult> AddSampleItem(NewSampleItem item, HttpContext http) =>
            (item.Name == TakenName ? Result.Failure(new Error(NameTaken, "The name is taken.")) : Result.Success())
                .ToResponse(http);

        /// <summary>Read one described item</summary>
        /// <remarks>An item that does not exist is answered 404.</remarks>
        /// <param name="id">The item's id.</param>
        internal static Ok<DescribedItem> GetDescribedItem(Guid id) => TypedResults.Ok(new DescribedItem(id, "sample"));

        /// <summary>Read one box</summary>
        /// <param name="id">The id of the box to read.</param>
        internal static Ok<SampleBox> GetSampleBox(Guid id) => TypedResults.Ok(new SampleBox(new SampleItem(id, "label"), null, null, null, default, null));

        /// <summary>List the things of a shape</summary>
        /// <param name="shape">The shape of the things to list; things of every shape without it.</param>
        internal static Ok<CursorPage<SampleThingDto>> ListThings([Microsoft.AspNetCore.Mvc.FromQuery] EnumName<SampleShape>? shape) =>
            TypedResults.Ok(new CursorPage<SampleThingDto>(
                shape is { } wanted ? [new SampleThingDto(Guid.Empty, wanted.Value)] : [], null, false));
    }

    /// <summary>An authentication scheme that never finds credentials.</summary>
    private sealed class NoCredentialsHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "NoCredentials";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.NoResult());
    }
}
