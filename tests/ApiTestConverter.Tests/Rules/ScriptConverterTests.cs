using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Tests.Rules;

public class ScriptConverterTests
{
    private static readonly JsonPath Root = JsonPath.Root;

    // ----- Status (D1, D11) -----

    [Theory]
    [InlineData("pm.test(\"Check\", function () { pm.response.to.have.status(200); });")]
    [InlineData("pm.test('Check', function () {\n    pm.response\n        .to.have\n        .status(200);\n});")]
    [InlineData("pm.test(\"Check\", () => { pm.expect(pm.response.code).to.eql(200); });")]
    [InlineData("pm.test(\"Check\", () => pm.expect(pm.response.code).to.equal(200));")]
    [InlineData("tests[\"Check\"] = responseCode.code === 200;")]
    [InlineData("tests[\"Check\"] = 200 == responseCode.code;")]
    [InlineData("pm.test(\"Check\", function () { pm.expect(responseCode.code === 200).to.be.true; });")]
    public void Status_code_is_recognized_in_every_form(string script)
    {
        var check = SingleCheck(script);

        Assert.Equal("Check", check.Name);
        Assert.Equal(new StatusEquals(200), Assert.Single(check.Assertions));
    }

    [Fact]
    public void Response_ok_means_status_200_and_success_means_2xx_as_in_postman()
    {
        Assert.Equal(new StatusEquals(200), OnlyAssertion("pm.response.to.be.ok;"));
        Assert.Equal(new StatusIsSuccess(), OnlyAssertion("pm.response.to.be.success;"));
    }

    [Theory]
    [InlineData("pm.expect(pm.response).to.have.status(201);")]
    [InlineData("pm.expect(pm.response).to.be.status(201);")]
    public void Expect_on_the_response_is_the_same_as_the_response_itself(string body)
    {
        Assert.Equal(new StatusEquals(201), OnlyAssertion(body));
    }

    [Theory]
    [InlineData("pm.expect(pm.response.code).to.be.oneOf([200, 201, 204]);")]
    [InlineData("pm.expect(responseCode.code).to.be.oneOf([200,201,204]);")]
    public void Status_one_of_several_codes(string body)
    {
        Assert.Equal(new StatusOneOf([200, 201, 204]), OnlyAssertion(body));
    }

    // ----- Headers (D14) -----

    [Theory]
    [InlineData("pm.response.to.have.header(\"Location\");", "exists")]
    [InlineData("pm.response.to.have.header(\"Location\", \"/api/tickets/7\");", "equals")]
    [InlineData("pm.expect(pm.response.headers.get(\"Location\")).to.eql(\"/api/tickets/7\");", "equals")]
    [InlineData("pm.expect(pm.response.headers.get(\"Location\")).to.include(\"/api/\");", "contains")]
    public void Header_checks_are_recognized(string body, string kind)
    {
        Assertion expected = kind switch
        {
            "exists" => new HeaderExists("Location"),
            "equals" => new HeaderEquals("Location", "/api/tickets/7"),
            _ => new HeaderContains("Location", "/api/"),
        };

        Assert.Equal(expected, OnlyAssertion(body));
    }

    [Fact]
    public void Legacy_header_check_is_recognized()
    {
        var check = SingleCheck("tests[\"Has location\"] = postman.getResponseHeader(\"Location\");");

        Assert.Equal(new HeaderExists("Location"), Assert.Single(check.Assertions));
    }

    // ----- Response time (D13) -----

    [Theory]
    [InlineData("pm.test(\"Fast\", function () { pm.expect(pm.response.responseTime).to.be.below(500); });")]
    [InlineData("pm.test(\"Fast\", function () { pm.expect(pm.response.responseTime).to.be.lessThan(500); });")]
    [InlineData("tests[\"Fast\"] = responseTime < 500;")]
    public void Response_time_is_recognized(string script)
    {
        Assert.Equal(new ResponseTimeBelow(500), Assert.Single(SingleCheck(script).Assertions));
    }

    // ----- JSON (D6) -----

    [Theory]
    [InlineData("const json = pm.response.json();", "pm.expect(json.id).to.eql(1);")]
    [InlineData("var json = JSON.parse(responseBody);", "pm.expect(json.id).to.eql(1);")]
    [InlineData("", "pm.expect(pm.response.json().id).to.eql(1);")]
    [InlineData("", "pm.expect(pm.response.json()[\"id\"]).to.equal(1);")]
    public void Json_value_is_recognized_with_or_without_a_local_variable(string declaration, string body)
    {
        var conversion = ScriptConverter.Convert($"{declaration}\npm.test(\"Id\", function () {{ {body} }});");

        Assert.Null(conversion.Remaining);
        Assert.Equal(new JsonEquals(Path("id"), "1"), Assert.Single(Assert.Single(conversion.Checks).Assertions));
    }

    [Fact]
    public void Json_path_with_index_and_alias_of_a_part()
    {
        var script = "const data = pm.response.json().data;\npm.test(\"Name\", function () { pm.expect(data.items[0].name).to.eql(\"Anna\"); });";

        var assertion = Assert.Single(SingleCheck(script).Assertions);

        Assert.Equal(new JsonEquals(new JsonPath([JsonPathSegment.Of("data"), JsonPathSegment.Of("items"), JsonPathSegment.Of(0), JsonPathSegment.Of("name")]), "\"Anna\""), assertion);
    }

    [Theory]
    [InlineData("pm.expect(pm.response.json().token).to.be.a(\"string\");", "type")]
    [InlineData("pm.expect(pm.response.json()).to.have.property(\"token\");", "property")]
    [InlineData("pm.expect(pm.response.json().items).to.have.lengthOf(2);", "length")]
    [InlineData("pm.expect(pm.response.json().items.length).to.eql(2);", "length")]
    [InlineData("pm.expect(pm.response.json().active).to.be.true;", "true")]
    public void Json_matchers_are_recognized(string body, string kind)
    {
        Assertion expected = kind switch
        {
            "type" => new JsonIsType(Path("token"), "string"),
            "property" => new JsonHasProperty(Root, "token"),
            "length" => new JsonLength(Path("items"), 2),
            _ => new JsonEquals(Path("active"), "true"),
        };

        Assert.Equal(expected, OnlyAssertion(body));
    }

    [Fact]
    public void Javascript_object_becomes_json_in_the_same_order()
    {
        var assertion = OnlyAssertion("pm.expect(pm.response.json()).to.eql({ id: 1, 'full name': \"Anna\", tags: [\"a\", null], score: -1.5, ok: false });");

        Assert.Equal(new JsonEquals(Root, "{\"id\":1,\"full name\":\"Anna\",\"tags\":[\"a\",null],\"score\":-1.5,\"ok\":false}"), assertion);
    }

    // ----- Presence, emptiness and comparisons -----

    [Theory]
    [InlineData("pm.expect(pm.response.json().id).to.exist;", Presence.Exists)]
    [InlineData("pm.expect(pm.response.json().id).to.not.be.null;", Presence.NotNull)]
    [InlineData("pm.expect(pm.response.json().id).not.to.be.null;", Presence.NotNull)]
    [InlineData("pm.expect(pm.response.json().id).to.be.not.undefined;", Presence.Defined)]
    public void Json_value_is_there(string body, Presence presence)
    {
        Assert.Equal(new JsonPresent(Path("id"), presence), OnlyAssertion(body));
    }

    [Theory]
    [InlineData("pm.expect(pm.response.headers.get(\"Location\")).to.exist;")]
    [InlineData("pm.expect(pm.response.headers.get(\"Location\")).to.not.be.undefined;")]
    public void Header_is_there(string body)
    {
        Assert.Equal(new HeaderExists("Location"), OnlyAssertion(body));
    }

    [Fact]
    public void Json_value_is_not_empty()
    {
        Assert.Equal(new JsonNotEmpty(Path("items")), OnlyAssertion("pm.expect(pm.response.json().items).to.not.be.empty;"));
    }

    [Theory]
    [InlineData("pm.expect(pm.response.json().total).to.be.above(0);", Comparison.Above)]
    [InlineData("pm.expect(pm.response.json().total).to.be.greaterThan(0);", Comparison.Above)]
    [InlineData("pm.expect(pm.response.json().total).to.be.at.least(0);", Comparison.AtLeast)]
    [InlineData("pm.expect(pm.response.json().total).to.be.lte(0);", Comparison.AtMost)]
    [InlineData("pm.expect(pm.response.json().total).to.be.below(0);", Comparison.Below)]
    public void Json_number_is_compared(string body, Comparison comparison)
    {
        Assert.Equal(new JsonCompare(Path("total"), comparison, 0), OnlyAssertion(body));
    }

    [Theory]
    [InlineData("pm.test(\"Some\", () => { pm.expect(pm.response.json().items.length).to.be.above(0); });")]
    [InlineData("pm.test(\"Some\", () => { pm.expect(pm.response.json().items).to.have.length.above(0); });")]
    [InlineData("pm.test(\"Some\", () => { pm.expect(pm.response.json().items).to.have.lengthOf.above(0); });")]
    [InlineData("tests[\"Some\"] = JSON.parse(responseBody).items.length > 0;")]
    public void Length_is_compared(string script)
    {
        Assert.Equal(new JsonLengthCompare(Path("items"), Comparison.Above, 0), Assert.Single(SingleCheck(script).Assertions));
    }

    [Theory]
    [InlineData("pm.response.to.be.json;")]
    [InlineData("pm.response.to.have.jsonBody();")]
    [InlineData("pm.expect(pm.response).to.be.json;")]
    public void Body_is_json(string body)
    {
        Assert.Equal(new BodyIsJson(), OnlyAssertion(body));
    }

    [Fact]
    public void Json_body_with_a_path_means_the_path_is_there()
    {
        var path = new JsonPath([JsonPathSegment.Of("data"), JsonPathSegment.Of("items"), JsonPathSegment.Of(0), JsonPathSegment.Of("id")]);

        Assert.Equal(new JsonPresent(path, Presence.Defined), OnlyAssertion("pm.response.to.have.jsonBody(\"data.items[0].id\");"));
        Assert.Equal(new JsonEquals(path, "7"), OnlyAssertion("pm.response.to.have.jsonBody(\"data.items[0].id\", 7);"));
    }

    // ----- Chains and more matchers -----

    [Theory]
    [InlineData("pm.expect(pm.response.json().items).to.be.an(\"array\").that.is.not.empty;", "array")]
    [InlineData("pm.expect(pm.response.json().items).to.be.an(\"array\").and.not.empty;", "array")]
    [InlineData("pm.expect(pm.response.json().items).to.exist.and.to.not.be.empty;", "exist")]
    public void Chain_gives_one_assertion_per_matcher(string body, string first)
    {
        Assertion expected = first == "array" ? new JsonIsType(Path("items"), "array") : new JsonPresent(Path("items"), Presence.Exists);

        var check = SingleCheck($"pm.test(\"Check\", function () {{ {body} }});");

        Assert.Equal(new Assertion[] { expected, new JsonNotEmpty(Path("items")) }, check.Assertions);
    }

    [Fact]
    public void Message_argument_is_left_out_and_length_chain_follows_a_type()
    {
        var check = SingleCheck("pm.test(\"Name\", () => { pm.expect(pm.response.json().name).to.be.a('string').and.to.have.lengthOf.at.least(1, \"Value should not be empty\"); });");

        Assert.Equal(new Assertion[] { new JsonIsType(Path("name"), "string"), new JsonLengthCompare(Path("name"), Comparison.AtLeast, 1) }, check.Assertions);
    }

    [Fact]
    public void Property_with_a_value_checks_both_and_makes_the_value_the_subject()
    {
        var check = SingleCheck("pm.test(\"Ok\", () => { pm.expect(pm.response.json()).to.have.property(\"success\", true); pm.expect(pm.response.json()).to.have.property(\"count\").that.is.above(0); });");

        Assert.Equal(
            new Assertion[]
            {
                new JsonHasProperty(Root, "success"), new JsonEquals(Path("success"), "true"),
                new JsonHasProperty(Root, "count"), new JsonCompare(Path("count"), Comparison.Above, 0),
            },
            check.Assertions);
    }

    [Fact]
    public void Within_is_at_least_and_at_most()
    {
        var check = SingleCheck("pm.test(\"Score\", () => { pm.expect(pm.response.json().score).to.be.within(0, 1); });");

        Assert.Equal(new Assertion[] { new JsonCompare(Path("score"), Comparison.AtLeast, 0), new JsonCompare(Path("score"), Comparison.AtMost, 1) }, check.Assertions);
    }

    [Theory]
    [InlineData("pm.expect(pm.response.json().message).to.include('created');", "\"created\"")]
    [InlineData("pm.expect(pm.response.json().tags).to.contain(7);", "7")]
    public void Json_value_includes_a_text_or_an_element(string body, string expected)
    {
        Assert.Equal(new JsonIncludes(Path(body.Contains("message") ? "message" : "tags"), expected), OnlyAssertion(body));
    }

    [Fact]
    public void Json_value_is_one_of_several_or_undefined()
    {
        Assert.Equal(new JsonOneOf(Path("status"), ["\"queued\"", "\"done\"", "1", "null"]), OnlyAssertion("pm.expect(pm.response.json().status).to.be.oneOf(['queued', 'done', 1, null]);"));
        Assert.Equal(new JsonUndefined(Path("password")), OnlyAssertion("pm.expect(pm.response.json().password).to.be.undefined;"));
    }

    [Fact]
    public void Status_in_a_list_of_codes()
    {
        Assert.Equal(new StatusOneOf([200, 429]), OnlyAssertion("pm.expect([200, 429]).to.include(pm.response.code);"));
    }

    [Fact]
    public void Response_assertions_can_be_chained()
    {
        var check = SingleCheck("pm.test(\"Ok\", () => { pm.response.to.have.status(200).and.to.have.header(\"Location\"); });");

        Assert.Equal(new Assertion[] { new StatusEquals(200), new HeaderExists("Location") }, check.Assertions);
    }

    // ----- Legacy forms (RealWorld collection) -----

    [Fact]
    public void Legacy_property_type_integer_and_regex_checks_with_a_fallback_alias()
    {
        var script = """
            var responseJSON = JSON.parse(responseBody);
            tests["Has article"] = responseJSON.hasOwnProperty("article");
            var article = responseJSON.article || {};
            tests["Has title"] = article.hasOwnProperty("title");
            tests["Tags is an array"] = Array.isArray(article.tagList);
            tests["Count is an integer"] = Number.isInteger(article.favoritesCount);
            tests["Created is ISO"] = /^\d{4,}-[01]\d$/i.test(article.createdAt);
            """;

        var conversion = ScriptConverter.Convert(script);

        Assert.Null(conversion.Remaining);
        Assert.Equal(
            new Assertion[]
            {
                new JsonHasProperty(Root, "article"),
                new JsonHasProperty(Path("article"), "title"),
                new JsonIsType(Path("article", "tagList"), "array"),
                new JsonIsInteger(Path("article", "favoritesCount")),
                new JsonMatches(Path("article", "createdAt"), "^\\d{4,}-[01]\\d$", IgnoreCase: true, Multiline: false),
            },
            conversion.Checks.SelectMany(c => c.Assertions));
    }

    [Fact]
    public void Condition_in_a_local_is_a_check()
    {
        var conversion = ScriptConverter.Convert("var is200Response = responseCode.code === 200;\ntests[\"Status\"] = is200Response;");

        Assert.Equal(new StatusEquals(200), Assert.Single(Assert.Single(conversion.Checks).Assertions));
    }

    [Fact]
    public void Chai_match_is_a_regex_check()
    {
        Assert.Equal(new JsonMatches(Path("id"), "^[a-f0-9]+$", false, false), OnlyAssertion("pm.expect(pm.response.json().id).to.match(/^[a-f0-9]+$/);"));
    }

    [Theory]
    [InlineData("var user = pm.response.json().user || {};\npm.test(\"Check\", () => { pm.expect(user.password).to.be.undefined; });")]
    [InlineData("var user = pm.response.json().user || {};\npm.test(\"Check\", () => { pm.expect(user.bio).to.not.be.null; });")]
    [InlineData("tests[\"Id\"] = /^\\d+$/y.test(pm.response.json().id);")]
    [InlineData("tests[\"Id\"] = /a.b/s.test(pm.response.json().id);")]
    public void Legacy_forms_that_would_change_meaning_are_not_converted(string script)
    {
        var conversion = ScriptConverter.Convert(script);

        Assert.Empty(conversion.Checks);
        Assert.Single(conversion.UnconvertedChecks);
    }

    // ----- Checks under if -----

    [Fact]
    public void Checks_under_if_and_else_get_the_condition_and_its_opposite()
    {
        var script = """
            var is200Response = responseCode.code === 200;
            if (is200Response) {
                var responseJSON = JSON.parse(responseBody);
                tests["Has articles"] = responseJSON.hasOwnProperty("articles");
                if (responseJSON.articles.length) {
                    tests["First has title"] = responseJSON.articles[0].hasOwnProperty("title");
                } else {
                    tests["Count is 0"] = responseJSON.articlesCount === 0;
                }
            }
            """;

        var conversion = ScriptConverter.Convert(script);

        Condition status = new StatusIs(Relation.Equal, 200);
        Condition some = new JsonLengthIs(Path("articles"), Relation.Above, 0);
        Assert.Null(conversion.Remaining);
        Assert.Equal(
            new Condition?[] { status, new All([status, some]), new All([status, new Not(some)]) },
            conversion.Checks.Select(c => c.When));
    }

    [Theory]
    [InlineData("pm.response.code >= 400", "status")]
    [InlineData("json && json.data && json.data.token", "and")]
    [InlineData("!(environment.isIntegrationTest)", "variable")]
    [InlineData("pm.response.json().length > 2", "length")]
    public void Conditions_are_recognized(string condition, string kind)
    {
        var script = $"const json = pm.response.json();\nif ({condition}) {{ pm.test(\"Check\", () => pm.response.to.have.status(200)); }}";

        Condition expected = kind switch
        {
            "status" => new StatusIs(Relation.AtLeast, 400),
            "and" => new All([new All([new JsonTruthy(Root), new JsonTruthy(Path("data"))]), new JsonTruthy(Path("data", "token"))]),
            "variable" => new Not(new VariableTruthy("isIntegrationTest")),
            _ => new JsonLengthIs(Root, Relation.Above, 2),
        };

        Assert.Equal(expected, SingleCheck(script).When);
    }

    [Theory]
    [InlineData("if (isReady()) { pm.test(\"A\", () => pm.response.to.have.status(200)); }")]
    [InlineData("if (pm.response.code === 200) { pm.test(\"A\", () => pm.response.to.have.status(200)); console.log(\"done\"); }")]
    [InlineData("pm.environment.set(\"mode\", \"x\");\nif (pm.environment.get(\"mode\")) { pm.test(\"A\", () => pm.response.to.have.status(200)); }")]
    public void If_with_an_unknown_condition_or_statement_is_not_converted(string script)
    {
        var conversion = ScriptConverter.Convert(script);

        Assert.Empty(conversion.Checks);
        Assert.Single(conversion.UnconvertedChecks);
    }

    // ----- Variables (D2, D4) -----

    [Theory]
    [InlineData("pm.expect(pm.response.json().id).to.eql(pm.variables.get(\"id\"));")]
    [InlineData("pm.expect(pm.response.json().id).to.equal(pm.collectionVariables.get('id'));")]
    [InlineData("pm.expect(pm.response.json().id).to.eql(pm.environment.get(\"id\"));")]
    [InlineData("pm.expect(pm.response.json().id).to.eql(postman.getGlobalVariable(\"id\"));")]
    public void Json_value_can_be_compared_with_a_variable(string body)
    {
        Assert.Equal(new JsonEqualsVariable(Path("id"), "id"), OnlyAssertion(body));
    }

    [Fact]
    public void Comparison_with_a_variable_that_the_script_itself_sets_is_not_converted()
    {
        var conversion = ScriptConverter.Convert(
            """
            pm.variables.set("id", 7);
            pm.test("Id", function () { pm.expect(pm.response.json().id).to.eql(pm.variables.get("id")); });
            """);

        Assert.Empty(conversion.Checks);
        Assert.Single(conversion.UnconvertedChecks);
    }

    // ----- Text (D5, D11) -----

    [Theory]
    [InlineData("pm.test(\"Text\", function () { pm.expect(pm.response.text()).to.eql(\"a\\r\\nb\"); });", "equals")]
    [InlineData("pm.test(\"Text\", function () { pm.expect(pm.response.text()).to.include(\"a\"); });", "contains")]
    [InlineData("tests[\"Text\"] = responseBody.has(\"a\");", "contains")]
    [InlineData("tests[\"Text\"] = responseBody === \"a\\r\\nb\";", "equals")]
    public void Text_checks_are_recognized(string script, string kind)
    {
        Assertion expected = kind == "equals" ? new TextEquals("a\r\nb") : new TextContains("a");

        Assert.Equal(expected, Assert.Single(SingleCheck(script).Assertions));
    }

    // ----- One test per request (D1) -----

    [Fact]
    public void Several_checks_keep_their_names_and_order()
    {
        var script = """
            pm.test("Status", function () { pm.response.to.have.status(201); });
            pm.test("Body", function () {
                pm.expect(pm.response.json().id).to.eql(7);
                pm.expect(pm.response.json().status).to.eql("Open");
            });
            """;

        var conversion = ScriptConverter.Convert(script);

        Assert.Equal(new[] { "Status", "Body" }, conversion.Checks.Select(c => c.Name));
        Assert.Equal(2, conversion.Checks[1].Assertions.Count);
    }

    // ----- Not converted -----

    [Theory]
    [InlineData("pm.expect(pm.response.json().status).to.not.eql(\"Closed\");")]
    [InlineData("pm.expect(_.every(pm.response.json(), function (t) { return t.ok; })).to.be.true;")]
    [InlineData("pm.response.to.have.jsonSchema(schema);")]
    [InlineData("pm.response.to.have.status(\"OK\");")]
    [InlineData("pm.expect(pm.response.text()).to.eql(expected);")]
    [InlineData("pm.expect(pm.response.json().id).to.not.exist;")]
    [InlineData("pm.expect(pm.response.json().id).to.not.not.be.null;")]
    [InlineData("pm.expect(pm.response.json().items).to.be.empty;")]
    [InlineData("pm.expect(pm.response.json().items).to.have.length.eql(2);")]
    [InlineData("pm.expect(pm.response.json().items).to.not.have.length.above(2);")]
    [InlineData("pm.expect(pm.response.json().total).to.be.above(max);")]
    [InlineData("pm.expect(pm.response.json().status).to.be.oneOf([{ a: 1 }]);")]
    [InlineData("pm.expect(pm.response.json()).to.have.property(\"a\", { b: 1 });")]
    [InlineData("pm.expect(pm.response.json()).to.not.have.property(\"a\");")]
    [InlineData("pm.expect(pm.response.json().tags).to.include({ a: 1 });")]
    [InlineData("pm.expect(pm.response.json().id).to.not.be.null.and.be.a(\"string\");")]
    [InlineData("pm.expect([200, code]).to.include(pm.response.code);")]
    [InlineData("pm.expect(pm.response.json().id).to.be.a(\"string\").and.foo;")]
    [InlineData("pm.expect(pm.response.code).to.be.oneOf([200, code]);")]
    [InlineData("pm.response.to.not.be.json;")]
    [InlineData("pm.response.to.have.jsonBody(\"items.0.id\");")]
    [InlineData("pm.response.to.have.jsonBody(\"items['id']\");")]
    [InlineData("pm.expect(pm.response.responseTime).to.be.above(5);")]
    public void Unknown_assertions_are_not_converted(string body)
    {
        var script = $"pm.test(\"Check\", function () {{ {body} }});";

        var conversion = ScriptConverter.Convert(script);

        Assert.Empty(conversion.Checks);
        Assert.Equal(script, conversion.Remaining);
        Assert.Single(conversion.UnconvertedChecks);
    }

    [Fact]
    public void A_check_is_converted_whole_or_not_at_all()
    {
        var script = """
            pm.test("Mixed", function () {
                pm.response.to.have.status(200);
                pm.response.json().forEach(function (c) { pm.expect(c).to.have.property("id"); });
            });
            """;

        var conversion = ScriptConverter.Convert(script);

        Assert.Empty(conversion.Checks);
        Assert.Equal(script, conversion.Remaining);
    }

    [Fact]
    public void Remaining_code_keeps_the_declarations_it_uses_and_the_original_text()
    {
        var script = """
            const json = pm.response.json();

            pm.test("Status", function () { pm.response.to.have.status(200); });

            pm.test("Sorted", function () {
                pm.expect(isSorted(json)).to.be.true;
            });
            """.ReplaceLineEndings("\n");

        var conversion = ScriptConverter.Convert(script);

        Assert.Equal("Status", Assert.Single(conversion.Checks).Name);
        Assert.Equal(
            "const json = pm.response.json();\n\npm.test(\"Sorted\", function () {\n    pm.expect(isSorted(json)).to.be.true;\n});",
            conversion.Remaining);
    }

    [Fact]
    public void Script_that_is_not_valid_javascript_is_kept_whole()
    {
        var conversion = ScriptConverter.Convert("pm.test(\"Broken\", function () {");

        Assert.Empty(conversion.Checks);
        Assert.Equal("pm.test(\"Broken\", function () {", conversion.Remaining);
    }

    [Fact]
    public void Saving_a_handled_variable_is_not_kept_as_todo()
    {
        var script = "const json = pm.response.json();\npm.collectionVariables.set(\"token\", json.access_token);";

        var conversion = ScriptConverter.Convert(script, new HashSet<string> { "token" });

        Assert.Null(conversion.Remaining);
        Assert.Equal(
            new HandledStatement("token", "pm.collectionVariables.set(\"token\", json.access_token);"),
            Assert.Single(conversion.HandledElsewhere));
    }

    [Fact]
    public void Saving_another_variable_is_kept_as_todo()
    {
        var script = "pm.collectionVariables.set(\"createdTicketId\", pm.response.json().id);";

        var conversion = ScriptConverter.Convert(script, new HashSet<string> { "token" });

        Assert.Equal(script, conversion.Remaining);
        Assert.Empty(conversion.UnconvertedChecks);
    }

    [Fact]
    public void Check_that_saves_a_handled_variable_is_converted_and_the_save_is_handled_elsewhere()
    {
        var script = """
            pm.test("Created", function () {
                const json = pm.response.json();
                pm.expect(json.id).to.be.a("number");
                pm.environment.set("ticketId", json.id);
            });
            """;

        var conversion = ScriptConverter.Convert(script, new HashSet<string> { "ticketId" });

        Assert.Null(conversion.Remaining);
        Assert.Equal(new JsonIsType(Path("id"), "number"), Assert.Single(Assert.Single(conversion.Checks).Assertions));
        Assert.Equal(new HandledStatement("ticketId", "pm.environment.set(\"ticketId\", json.id);"), Assert.Single(conversion.HandledElsewhere));
    }

    [Fact]
    public void Check_that_only_saves_a_handled_variable_checks_that_the_body_is_json()
    {
        var script = "pm.test(\"Save id\", function () { var json = pm.response.json(); pm.environment.set(\"id\", json.id); });";

        var conversion = ScriptConverter.Convert(script, new HashSet<string> { "id" });

        Assert.Equal(new BodyIsJson(), Assert.Single(Assert.Single(conversion.Checks).Assertions));
        Assert.Single(conversion.HandledElsewhere);
    }

    [Theory]
    [InlineData("pm.environment.set(\"other\", json.id);")]
    [InlineData("pm.environment.set(\"ticketId\", json.id + 1);")]
    public void Check_that_saves_another_variable_or_a_computed_value_is_not_converted(string save)
    {
        var script = $"pm.test(\"Created\", function () {{ const json = pm.response.json(); pm.expect(json.id).to.be.a(\"number\"); {save} }});";

        var conversion = ScriptConverter.Convert(script, new HashSet<string> { "ticketId" });

        Assert.Empty(conversion.Checks);
        Assert.Empty(conversion.HandledElsewhere);
        Assert.Single(conversion.UnconvertedChecks);
    }

    // ----- Response time with a limit in a variable -----

    [Theory]
    [InlineData("const max = Number(pm.variables.get(\"maxTime\"));\npm.test(`Faster than ${max} ms`, () => { pm.expect(pm.response.responseTime).to.be.below(max); });")]
    [InlineData("pm.test(`Faster than ${pm.environment.get(\"maxTime\")} ms`, () => { const max = Number(pm.environment.get(\"maxTime\")); pm.expect(pm.response.responseTime).to.be.below(max); });")]
    public void Response_time_can_have_its_limit_and_its_name_from_a_variable(string script)
    {
        var check = SingleCheck(script);

        Assert.Equal("Faster than {{maxTime}} ms", check.Name);
        Assert.True(check.NameHasVariables);
        Assert.Equal(new ResponseTimeBelowVariable("maxTime"), Assert.Single(check.Assertions));
    }

    [Theory]
    [InlineData("let max = Number(pm.variables.get(\"maxTime\"));\nmax = 1;\npm.test(\"Fast\", () => { pm.expect(pm.response.responseTime).to.be.below(max); });")]
    [InlineData("pm.variables.set(\"maxTime\", 1);\npm.test(\"Fast\", () => { pm.expect(pm.response.responseTime).to.be.below(Number(pm.variables.get(\"maxTime\"))); });")]
    [InlineData("const max = Number(pm.variables.get(\"maxTime\")) * 2;\npm.test(\"Fast\", () => { pm.expect(pm.response.responseTime).to.be.below(max); });")]
    [InlineData("pm.test(`Fast ${Date.now()}`, () => { pm.expect(pm.response.responseTime).to.be.below(500); });")]
    [InlineData("tests[\"Positive\"] = pm.response.json().total > 0;")]
    public void Limit_or_name_that_is_not_just_a_variable_is_not_converted(string script)
    {
        var conversion = ScriptConverter.Convert(script);

        Assert.Empty(conversion.Checks);
        Assert.Single(conversion.UnconvertedChecks);
    }

    [Fact]
    public void No_script_gives_nothing()
    {
        Assert.Same(ScriptConversion.Empty, ScriptConverter.Convert(null));
        Assert.Same(ScriptConversion.Empty, ScriptConverter.Convert("  "));
    }

    // ----- Helpers -----

    private static Check SingleCheck(string script)
    {
        var conversion = ScriptConverter.Convert(script);
        Assert.Null(conversion.Remaining);
        return Assert.Single(conversion.Checks);
    }

    /// <summary>The single assertion of a pm.test whose body is <paramref name="body"/>.</summary>
    private static Assertion OnlyAssertion(string body) =>
        Assert.Single(SingleCheck($"pm.test(\"Check\", function () {{ {body} }});").Assertions);

    private static JsonPath Path(params string[] properties) =>
        new(properties.Select(p => JsonPathSegment.Of(p)).ToList());
}
