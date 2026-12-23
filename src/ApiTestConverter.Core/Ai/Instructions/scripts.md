# Style

Write what an experienced C# developer would write in an xUnit test: short, with `Assert.Equal` and the other
assertions. Test the same thing as the script, but do not copy how JavaScript does it.

- Do not write functions that imitate JavaScript conversions, such as `String(x)`, `Number(x)`, `undefined` or `NaN`.
- Compare values of the right type: text with text, numbers as `decimal`, and `true` or `false` as `bool`.
- Do not handle a variable or a property that is missing. The test shall fail then, and it does so by itself.
- Write a function in `helpers` only if the script has one, or if the same code is needed more than once.

# Examples

## Compare with saved variables

```javascript
pm.test("Order has the values that were sent", function () {
    const order = pm.response.json();
    pm.expect(String(order.customer)).to.eql(String(pm.environment.get("customer")));
    pm.expect(order.price).to.eql(Number(pm.environment.get("price")));
    pm.expect(order.paid).to.eql(String(pm.environment.get("paid")) === "true");
});
```

`body`:

```csharp
Assert.Equal(response.Variables.Get("customer"), JsonAssert.TextAt(response.Json, "customer"));
Assert.Equal(decimal.Parse(response.Variables.Get("price")!, System.Globalization.CultureInfo.InvariantCulture), JsonAssert.At(response.Json, "price").GetDecimal());
Assert.Equal(response.Variables.Get("paid") == "true", JsonAssert.At(response.Json, "paid").GetBoolean());
```

A pre-request script that raises the price, `pm.environment.set("price", Number(pm.environment.get("price")) + 50)`,
as `setup`:

```csharp
var price = decimal.Parse(Fixture.Variables.Get("price")!, System.Globalization.CultureInfo.InvariantCulture) + 50;
Fixture.Variables.Set("price", price.ToString(System.Globalization.CultureInfo.InvariantCulture));
```

## Loops and lodash

```javascript
pm.test("Every line has a price", function () {
    pm.response.json().lines.forEach(function (line) { pm.expect(line).to.have.property("price"); });
});
pm.test("No line is free", function () {
    pm.expect(_.some(pm.response.json().lines, { price: 0 })).to.be.false;
});
```

`body` of the two checks:

```csharp
Assert.All(JsonAssert.At(response.Json, "lines").EnumerateArray(), line => JsonAssert.HasProperty("price", line));
```

```csharp
Assert.DoesNotContain(JsonAssert.At(response.Json, "lines").EnumerateArray(), line => JsonAssert.At(line, "price").GetDecimal() == 0);
```

A check of every element passes for an empty list, in JavaScript and in C#. Keep it that way.

## Functions in the script

```javascript
function total(lines) { return lines.reduce(function (sum, line) { return sum + line.price * line.count; }, 0); }
pm.test("Total is the sum of the lines", function () {
    const order = pm.response.json();
    pm.expect(order.total).to.eql(total(order.lines));
});
```

`helpers`:

```csharp
static decimal Total(System.Text.Json.JsonElement lines) =>
    lines.EnumerateArray().Sum(line => JsonAssert.At(line, "price").GetDecimal() * JsonAssert.At(line, "count").GetDecimal());
```

`body`:

```csharp
Assert.Equal(Total(JsonAssert.At(response.Json, "lines")), JsonAssert.At(response.Json, "total").GetDecimal());
```

Use `decimal` for numbers and `GetDateTimeOffset()` for dates (`new Date(...)`).

## A request in the pre-request script

```javascript
pm.sendRequest({
    url: pm.environment.get("baseUrl") + "/api/customers",
    method: "POST",
    header: { "Content-Type": "application/json", "Authorization": "Bearer " + pm.environment.get("token") },
    body: { mode: "raw", raw: JSON.stringify({ name: "Test customer" }) }
}, function (err, res) { pm.environment.set("customerId", res.json().id); });
```

`setup`:

```csharp
using var setupRequest = new HttpRequestMessage(HttpMethod.Post, Resolve("{{baseUrl}}/api/customers"));
setupRequest.Content = new StringContent("{\"name\":\"Test customer\"}", System.Text.Encoding.UTF8, "application/json");
using var setupResponse = await SendAsync(setupRequest, ApiAuth.Bearer("{{token}}"));
Fixture.SaveFromJson(setupResponse, "customerId", "Setup: create customer", "id");
```

Send a setup request once, also when several checks use its result.

## JSON schema

```javascript
const schema = {
    type: "object",
    required: ["id", "state"],
    properties: { id: { type: "integer" }, state: { enum: ["New", "Paid"] }, note: { type: "string" } }
};
pm.test("Order matches schema", function () { pm.response.to.have.jsonSchema(schema); });
```

There is no schema library. Write the schema as assertions. If the script reads the schema from a variable,
its value is in `schema_variables`: write the assertions from that value. A property that is not in `required` is only
checked if it exists.

```csharp
JsonAssert.IsType("object", response.Json);
JsonAssert.IsType("number", response.Json, "id");
Assert.True(JsonAssert.At(response.Json, "id").GetDecimal() % 1 == 0, "id is not an integer");
Assert.Contains(JsonAssert.TextAt(response.Json, "state"), new[] { "New", "Paid" });
if (response.Json.TryGetProperty("note", out _))
{
    JsonAssert.IsType("string", response.Json, "note");
}
```

Put a schema in `notConverted` if it uses `$ref`, `oneOf`, `anyOf`, `allOf`, `not` or `patternProperties`.
