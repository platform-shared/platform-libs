using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// <see cref="ApiDocumentChecks"/> names each way an API document falls short — an operation without a success, a success
/// with no body type or an anonymous one, an error answer that is not the platform's problem — and passes a whole one.
/// </summary>
[TestFixture]
public sealed class ApiDocumentChecksTests
{
    private const string Problem = """{ "content": { "application/problem+json": { "schema": { "$ref": "#/components/schemas/PlatformProblemDetails" } } } }""";
    private const string Components = """
        "components": { "schemas": {
          "Item": { "type": "object", "properties": { "id": { "type": "string" } } },
          "PlatformProblemDetails": { "type": "object", "properties": { "errorCode": { "type": "string" }, "traceId": { "type": "string" } } },
          "ProblemDetails": { "type": "object", "properties": { "title": { "type": "string" } } }
        } }
        """;

    [Test]
    public void AWholeDocument_ShouldHaveNoProblem()
    {
        var document = Document($$"""
            "/items/{id}": { "get": { "responses": {
              "200": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Item" } } } },
              "404": {{Problem}} } } },
            "/items": {
              "get": { "responses": { "200": { "content": { "application/json": { "schema": { "type": "array", "items": { "$ref": "#/components/schemas/Item" } } } } } } },
              "post": { "responses": { "204": { "description": "No Content" }, "400": {{Problem}} } } },
            "/login": { "get": { "responses": { "302": { "description": "Found" } } } }
            """);

        ApiDocumentChecks.ProblemsOf(document).Should().BeEmpty();
    }

    [Test]
    public void EachShortcoming_ShouldBeNamed_WithItsOperationAndAnswer()
    {
        var document = Document($$"""
            "/silent": { "get": { "responses": { "404": {{Problem}} } } },
            "/untyped": { "post": { "responses": { "200": { "description": "OK" } } } },
            "/anonymous": { "get": { "responses": { "200": { "content": { "application/json": { "schema": { "type": "object", "properties": { "inviteId": { "type": "string" } } } } } } } } },
            "/framework-problem": { "get": { "responses": { "204": { "description": "No Content" }, "409": { "content": { "application/problem+json": { "schema": { "$ref": "#/components/schemas/ProblemDetails" } } } } } } },
            "/bare-error": { "get": { "responses": { "204": { "description": "No Content" }, "503": { "description": "Service Unavailable" } } } }
            """);

        ApiDocumentChecks.ProblemsOf(document).Should().BeEquivalentTo(
            "GET /silent: no success answer",
            "POST /untyped 200: a success that names no body — 204 says there is none",
            "GET /anonymous 200: a body of no named type",
            "GET /framework-problem 409: not the platform's problem",
            "GET /bare-error 503: not the platform's problem");
    }

    /// <summary>A body that is not JSON — an image — is a body of its own type, which a client takes as it comes.</summary>
    [Test]
    public void ASuccessOfAnotherMediaType_ShouldBeABody()
    {
        var document = Document("""
            "/items/{id}/picture": { "get": { "responses": { "200": { "content": { "image/webp": { } } } } } }
            """);

        ApiDocumentChecks.ProblemsOf(document).Should().BeEmpty();
    }

    [Test]
    public void TheAnswersAnOperationLacks_ShouldBeNamed_ByItsMethodAndPath()
    {
        var document = Document($$"""
            "/items/{id}": {
              "put": { "responses": { "204": { "description": "No Content" }, "404": {{Problem}} } },
              "get": { "responses": { "200": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Item" } } } }, "409": {{Problem}} } } }
            """);
        var expected = new Dictionary<string, int[]>
        {
            ["PUT /items/{id}"] = [404, 409],
            ["GET /items/{id}"] = [409],
            ["DELETE /items/{id}"] = [404]
        };

        ApiDocumentChecks.MissingAnswers(document, expected).Should().BeEquivalentTo(
            "PUT /items/{id}: no 409", "DELETE /items/{id}: no 404");
    }

    private static JsonElement Document(string paths) =>
        JsonDocument.Parse($$"""{ "paths": { {{paths}} }, {{Components}} }""").RootElement;
}
