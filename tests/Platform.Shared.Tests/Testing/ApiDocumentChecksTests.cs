using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// <see cref="ApiDocumentChecks"/> names each way an API document falls short — one line per shortcoming, naming the
/// document's part, the operation, its answer or the schema — and passes a whole one: each case breaks one rule of a whole
/// document and expects its line alone.
/// </summary>
[TestFixture]
public sealed class ApiDocumentChecksTests
{
    private const string Problem = """
        "content": { "application/problem+json": { "schema": { "$ref": "#/components/schemas/PlatformProblemDetails" } } }
        """;

    private const string ItemId = """
        { "name": "id", "in": "path", "required": true, "description": "The item's id.", "schema": { "type": "string" } }
        """;

    private const string Whole = $$"""
        {
          "info": { "title": "Catalog service", "version": "1.2.0", "description": "The catalog's items and their prices." },
          "tags": [
            { "name": "Items", "description": "The catalog's items, each with its price." },
            { "name": "Sign-in", "description": "A person's sign-in: the browser's navigations." }
          ],
          "paths": {
            "/items/{id}": {
              "get": {
                "tags": [ "Items" ], "operationId": "GetItem", "summary": "Read one item",
                "parameters": [ {{ItemId}} ],
                "responses": {
                  "200": { "description": "OK", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Item" } } } },
                  "401": { "description": "Unauthorized", "x-error-codes": [ "General.Unauthorized" ], {{Problem}} },
                  "404": { "description": "Not Found", "x-error-codes": [ "Item.NotFound" ], {{Problem}} }
                },
                "security": [ { "Bearer": [ ] } ]
              }
            },
            "/items": {
              "get": {
                "tags": [ "Items" ], "operationId": "ListItems", "summary": "List the catalog",
                "responses": {
                  "200": { "description": "OK", "content": { "application/json": { "schema": { "type": "array", "items": { "$ref": "#/components/schemas/Item" } } } } }
                }
              },
              "post": {
                "tags": [ "Items" ], "operationId": "AddItem", "summary": "Add an item to the catalog",
                "requestBody": { "description": "The item to add.", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Item" } } } },
                "responses": {
                  "204": { "description": "No Content" },
                  "400": { "description": "Bad Request", "x-error-codes": [ "General.Validation" ], {{Problem}} }
                }
              }
            },
            "/items/{id}/picture": {
              "get": {
                "tags": [ "Items" ], "operationId": "GetItemPicture", "summary": "Read the picture of an item",
                "parameters": [ {{ItemId}} ],
                "responses": { "200": { "description": "OK", "content": { "image/webp": { } } } }
              }
            },
            "/login": {
              "get": {
                "tags": [ "Sign-in" ], "operationId": "SignIn", "summary": "Lead the browser to the sign-in",
                "responses": { "302": { "description": "Found" } }
              }
            }
          },
          "components": {
            "schemas": {
              "Item": {
                "type": "object", "description": "An item of the catalog.",
                "properties": {
                  "id": { "type": "string", "description": "The item's id." },
                  "price": { "type": "integer", "description": "What the item costs, in cents." }
                }
              },
              "PlatformProblemDetails": {
                "type": "object", "description": "An error answer of the platform.",
                "properties": {
                  "errorCode": { "type": "string", "description": "The code a client branches on." },
                  "traceId": { "type": "string", "description": "The request's trace, as its log lines carry it." }
                }
              }
            }
          }
        }
        """;

    [Test]
    public void AWholeDocument_ShouldHaveNoProblem()
    {
        ApiDocumentChecks.ProblemsOf(Document(_ => { })).Should().BeEmpty();
    }

    [TestCaseSource(nameof(Shortcomings))]
    public void EachShortcoming_ShouldBeNamed_AndNothingElse(Action<JsonNode> breakIt, string problem)
    {
        ApiDocumentChecks.ProblemsOf(Document(breakIt)).Should().Equal(problem);
    }

    [Test]
    public void TheCodesAnOperationLacks_ShouldBeNamed_ByItsMethodPathAndStatus()
    {
        var document = Document(_ => { });
        var expected = new Dictionary<string, (int Status, string Code)[]>
        {
            ["GET /items/{id}"] = [(404, "Item.NotFound"), (404, "Item.Archived"), (409, "Item.Locked")],
            ["POST /items"] = [(400, "General.Validation")],
            ["DELETE /items/{id}"] = [(404, "Item.NotFound")]
        };

        ApiDocumentChecks.MissingAnswers(document, expected).Should().BeEquivalentTo(
            "GET /items/{id} 404: no Item.Archived", "GET /items/{id} 409: no Item.Locked", "DELETE /items/{id} 404: no Item.NotFound");
    }

    private static IEnumerable<TestCaseData> Shortcomings()
    {
        // What every answer must be.
        yield return Case("NoSuccess", d => Answers(d, "/items/{id}", "get").Remove("200"), "GET /items/{id}: no success answer");
        yield return Case(
            "ASuccessWithoutABody",
            d =>
            {
                Answers(d, "/items", "post").Remove("204");
                Answers(d, "/items", "post")["200"] = Node("""{ "description": "OK" }""");
            },
            "POST /items 200: a success that names no body — 204 says there is none");
        yield return Case(
            "AnAnonymousBody",
            d => Answers(d, "/items", "get")["200"]!["content"]!["application/json"]!["schema"] = Node("""{ "type": "object" }"""),
            "GET /items 200: a body of no named type");
        yield return Case(
            "AnotherProblem",
            d => Answers(d, "/items/{id}", "get")["404"]!["content"]!["application/problem+json"]!["schema"] = Node("""{ "type": "object" }"""),
            "GET /items/{id} 404: not the platform's problem");
        yield return Case(
            "AnErrorWithoutABody",
            d => Answers(d, "/items/{id}", "get")["404"]!.AsObject().Remove("content"),
            "GET /items/{id} 404: not the platform's problem");

        // What the document says of itself and of its tags.
        foreach (var part in new[] { "title", "version", "description" })
        {
            yield return Case($"NoInfo_{part}", d => d["info"]!.AsObject().Remove(part), $"info: no {part}");
        }

        yield return Case("AnUndescribedTag", d => d["tags"]![0]!.AsObject().Remove("description"), "tag Items: not described");
        yield return Case(
            "AnUndeclaredTag", d => Operation(d, "/items", "get")["tags"] = Node("""[ "Orders" ]"""), "tag Orders: not described");
        yield return Case(
            "ATagRepeatingItsName", d => d["tags"]![0]!["description"] = "Items.", "tag Items: its description only repeats its name");

        // What each operation says.
        yield return Case("NoTag", d => Operation(d, "/items", "get").Remove("tags"), "GET /items: no tag");
        yield return Case(
            "TwoTags", d => Operation(d, "/items", "get")["tags"] = Node("""[ "Items", "Sign-in" ]"""), "GET /items: more than one tag");
        yield return Case("NoOperationId", d => Operation(d, "/items", "get").Remove("operationId"), "GET /items: no operation id");
        yield return Case(
            "AnOperationIdInCamelCase",
            d => Operation(d, "/items", "get")["operationId"] = "listItems",
            "GET /items: the operation id listItems is not PascalCase");
        yield return Case(
            "AnOperationIdTwice",
            d => Operation(d, "/items", "post")["operationId"] = "ListItems",
            "POST /items: the operation id ListItems is another operation's too");
        yield return Case("NoSummary", d => Operation(d, "/items", "get").Remove("summary"), "GET /items: no summary");
        foreach (var (name, summary) in new[]
                 {
                     ("AFinalPeriod", "List the catalog."),
                     ("ALowerCaseStart", "list the catalog"),
                     ("TwoLines", "List the catalog\nwhole"),
                     ("TooLong", "List " + new string('x', 80))
                 })
        {
            yield return Case(
                $"ASummaryWith{name}",
                d => Operation(d, "/items", "get")["summary"] = summary,
                "GET /items: the summary is not a short phrase — one line of at most 80 characters, a capital first, no final period");
        }

        yield return Case(
            "ASummaryRepeatingTheId",
            d => Operation(d, "/items", "get")["summary"] = "List items",
            "GET /items: the summary only repeats the operation id");
        yield return Case(
            "AnUndescribedParameter",
            d => Operation(d, "/items/{id}", "get")["parameters"]![0]!.AsObject().Remove("description"),
            "GET /items/{id}: the path parameter id is not described");
        yield return Case(
            "AParameterRepeatingItsName",
            d => Operation(d, "/items/{id}", "get")["parameters"]![0]!["description"] = "The id.",
            "GET /items/{id}: the path parameter id's description only repeats its name");
        yield return Case(
            "AnUndescribedBody",
            d => Operation(d, "/items", "post")["requestBody"]!.AsObject().Remove("description"),
            "POST /items: the request body is not described");
        yield return Case(
            "AnErrorNamingNoCode",
            d => Answers(d, "/items/{id}", "get")["404"]!.AsObject().Remove("x-error-codes"),
            "GET /items/{id} 404: names no error code");
        yield return Case(
            "ACodeOutOfForm",
            d => Answers(d, "/items/{id}", "get")["404"]!["x-error-codes"] = Node("""[ "NotFound" ]"""),
            "GET /items/{id} 404: the code NotFound is not Area.Reason");
        yield return Case(
            "ACallerRequiredWithoutSecurity",
            d => Operation(d, "/items/{id}", "get").Remove("security"),
            "GET /items/{id}: answers 401 yet names no security requirement");

        // What each schema says.
        yield return Case(
            "ASchemaWithTheDtoSuffix",
            d => d["components"]!["schemas"]!["ItemDto"] = Node("""{ "type": "object", "description": "An item as a client reads it." }"""),
            "schema ItemDto: not a PascalCase type's name without the Dto suffix");
        yield return Case(
            "ASchemaInSnakeCase",
            d => d["components"]!["schemas"]!["item_view"] = Node("""{ "type": "object", "description": "An item as a client reads it." }"""),
            "schema item_view: not a PascalCase type's name without the Dto suffix");
        yield return Case(
            "AnUndescribedSchema", d => Schema(d, "Item").Remove("description"), "schema Item: not described");
        yield return Case(
            "ASchemaRepeatingItsName",
            d => Schema(d, "Item")["description"] = "An item.",
            "schema Item: its description only repeats its name");
        yield return Case(
            "AnUndescribedProperty",
            d => Schema(d, "Item")["properties"]!["price"]!.AsObject().Remove("description"),
            "schema Item: the property price is not described");
        yield return Case(
            "APropertyRepeatingItsName",
            d => Schema(d, "Item")["properties"]!["price"]!["description"] = "Price",
            "schema Item: the property price's description only repeats its name");

        // A member a comment named by <see cref>, as the generator writes it: its type, then its owner and name.
        yield return Case(
            "ASchemaNamingAGenericsMember",
            d => Schema(d, "Item")["description"] = "An item of the catalog; bool CursorPage&lt;T&gt;.HasMore tells whether more come.",
            $"schema Item: its {NamesASignature}");
        yield return Case(
            "APropertyNamingAMember",
            d => Schema(d, "Item")["properties"]!["price"]!["description"] = "What it costs, in the unit of string? Item.Currency.",
            $"schema Item: the property price's {NamesASignature}");
        yield return Case(
            "AParameterNamingAMember",
            d => Operation(d, "/items/{id}", "get")["parameters"]![0]!["description"] = "The item's id, as Guid Item.Id holds it.",
            $"GET /items/{{id}}: the path parameter id's {NamesASignature}");
        yield return Case(
            "AnOperationNamingAMember",
            d => Operation(d, "/items", "get")["description"] = "Every item; IReadOnlyList&lt;Item&gt; Catalog.Items in its order.",
            $"GET /items: its {NamesASignature}");
    }

    private const string NamesASignature = "description names a member by its C# signature — <c> names it";

    [TestCase("Codes such as Item.NotFound are named by the answer.")]
    [TestCase("Reason: `Item.NotFound`, `General.Validation`.")]
    [TestCase("Is it ready? Item.Status says.")]
    public void APlainSentence_ShouldNotBeTakenForASignature(string description) =>
        ApiDocumentChecks.ProblemsOf(Document(d => Schema(d, "Item")["description"] = description)).Should().BeEmpty();

    private static TestCaseData Case(string name, Action<JsonNode> breakIt, string problem) =>
        new TestCaseData(breakIt, problem).SetName($"{nameof(EachShortcoming_ShouldBeNamed_AndNothingElse)}_{name}");

    private static JsonObject Operation(JsonNode document, string path, string method) =>
        document["paths"]![path]![method]!.AsObject();

    private static JsonObject Answers(JsonNode document, string path, string method) =>
        Operation(document, path, method)["responses"]!.AsObject();

    private static JsonObject Schema(JsonNode document, string name) =>
        document["components"]!["schemas"]![name]!.AsObject();

    private static JsonNode Node(string json) => JsonNode.Parse(json)!;

    private static JsonElement Document(Action<JsonNode> breakIt)
    {
        var document = Node(Whole);
        breakIt(document);
        return JsonDocument.Parse(document.ToJsonString()).RootElement;
    }
}
