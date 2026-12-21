import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { diffContracts } from "./check-contract.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");

// A document with one operation: GET/POST /things, a request schema and a 200 response schema.
function doc({ request, response, parameters, status = "200", requestRequired, extra } = {}) {
  const operation = { parameters, responses: {} };
  if (response !== undefined)
    operation.responses[status] = { content: { "application/json": { schema: response } } };
  else operation.responses[status] = { description: "ok" };
  if (request !== undefined)
    operation.requestBody = { required: requestRequired, content: { "application/json": { schema: request } } };
  return { openapi: "3.1.0", paths: { "/things": { post: operation, ...extra } }, components: { schemas: {} } };
}

const obj = (properties, required = []) => ({ type: "object", properties, required });
const str = { type: "string" };
const int = { type: "integer" };

// [name, old, new, expected number of breaks (0 = allowed)]
const cases = [
  // operations and statuses
  ["operation removed", doc({}), { openapi: "3.1.0", paths: {} }, 1],
  ["method removed", doc({ extra: { get: { responses: { 200: {} } } } }), doc({}), 1],
  ["success status removed", doc({ status: "200" }), doc({ status: "201" }), 1],
  ["operation added", doc({}), doc({ extra: { get: { responses: { 200: {} } } } }), 0],
  ["success status added", doc({}), (() => { const d = doc({}); d.paths["/things"].post.responses["202"] = {}; return d; })(), 0],
  ["error status removed", (() => { const d = doc({}); d.paths["/things"].post.responses["404"] = {}; return d; })(), doc({}), 0],
  ["description changed", doc({ response: { ...str, description: "a" } }), doc({ response: { ...str, description: "b" } }), 0],

  // request side
  ["new required request property", doc({ request: obj({ a: str }) }), doc({ request: obj({ a: str, b: str }, ["b"]) }), 1],
  ["new optional request property", doc({ request: obj({ a: str }) }), doc({ request: obj({ a: str, b: str }) }), 0],
  ["request property becomes required", doc({ request: obj({ a: str }) }), doc({ request: obj({ a: str }, ["a"]) }), 1],
  ["request property becomes optional", doc({ request: obj({ a: str }, ["a"]) }), doc({ request: obj({ a: str }) }), 0],
  ["request property removed", doc({ request: obj({ a: str, b: str }) }), doc({ request: obj({ a: str }) }), 1],
  ["request enum value removed", doc({ request: { type: "string", enum: ["a", "b"] } }), doc({ request: { type: "string", enum: ["a"] } }), 1],
  ["request enum value added", doc({ request: { type: "string", enum: ["a"] } }), doc({ request: { type: "string", enum: ["a", "b"] } }), 0],
  ["request type narrowed number to integer", doc({ request: { type: "number" } }), doc({ request: int }), 1],
  ["request type widened integer to number", doc({ request: int }), doc({ request: { type: "number" } }), 0],
  ["request type changed", doc({ request: str }), doc({ request: int }), 1],
  ["request becomes non-nullable", doc({ request: { type: ["string", "null"] } }), doc({ request: str }), 1],
  ["request becomes nullable", doc({ request: str }), doc({ request: { type: ["string", "null"] } }), 0],
  ["request maxLength tightened", doc({ request: { ...str, maxLength: 10 } }), doc({ request: { ...str, maxLength: 5 } }), 1],
  ["request maxLength loosened", doc({ request: { ...str, maxLength: 10 } }), doc({ request: { ...str, maxLength: 20 } }), 0],
  ["request minimum added", doc({ request: int }), doc({ request: { ...int, minimum: 1 } }), 1],
  ["request media type removed", doc({ request: str }), (() => { const d = doc({ request: str }); const c = d.paths["/things"].post.requestBody.content; c["text/plain"] = c["application/json"]; delete c["application/json"]; return d; })(), 1],
  ["request body becomes required", doc({ request: str }), doc({ request: str, requestRequired: true }), 1],
  ["request body added", doc({}), doc({ request: str, requestRequired: true }), 1],
  ["request body removed", doc({ request: str }), doc({}), 1],
  ["request array item narrowed", doc({ request: { type: "array", items: str } }), doc({ request: { type: "array", items: int } }), 1],

  // parameters
  ["new required parameter", doc({}), doc({ parameters: [{ name: "q", in: "query", required: true, schema: str }] }), 1],
  ["new optional parameter", doc({}), doc({ parameters: [{ name: "q", in: "query", schema: str }] }), 0],
  ["parameter becomes required", doc({ parameters: [{ name: "q", in: "query", schema: str }] }), doc({ parameters: [{ name: "q", in: "query", required: true, schema: str }] }), 1],
  ["parameter type narrowed", doc({ parameters: [{ name: "q", in: "query", schema: { type: "number" } }] }), doc({ parameters: [{ name: "q", in: "query", schema: int }] }), 1],
  ["parameter removed", doc({ parameters: [{ name: "q", in: "query", schema: str }] }), doc({}), 1],

  // response side
  ["response property removed", doc({ response: obj({ a: str, b: str }) }), doc({ response: obj({ a: str }) }), 1],
  ["response property added", doc({ response: obj({ a: str }) }), doc({ response: obj({ a: str, b: str }) }), 0],
  ["response property no longer required", doc({ response: obj({ a: str }, ["a"]) }), doc({ response: obj({ a: str }) }), 1],
  ["response property becomes required", doc({ response: obj({ a: str }) }), doc({ response: obj({ a: str }, ["a"]) }), 0],
  ["response type changed", doc({ response: obj({ a: str }) }), doc({ response: obj({ a: int }) }), 1],
  ["response widened to nullable", doc({ response: str }), doc({ response: { type: ["string", "null"] } }), 1],
  ["response narrowed from nullable", doc({ response: { type: ["string", "null"] } }), doc({ response: str }), 0],
  ["response 3.0 nullable flag", doc({ response: str }), doc({ response: { ...str, nullable: true } }), 1],
  ["response integer to number", doc({ response: int }), doc({ response: { type: "number" } }), 1],
  ["response number to integer", doc({ response: { type: "number" } }), doc({ response: int }), 0],
  ["response enum value added", doc({ response: { type: "string", enum: ["a"] } }), doc({ response: { type: "string", enum: ["a", "b"] } }), 0],
  ["response enum value removed", doc({ response: { type: "string", enum: ["a", "b"] } }), doc({ response: { type: "string", enum: ["a"] } }), 0],
  ["response media type removed", doc({ response: str }), (() => { const d = doc({ response: str }); const c = d.paths["/things"].post.responses["200"].content; c["text/plain"] = c["application/json"]; delete c["application/json"]; return d; })(), 1],
  ["response media type added", doc({ response: str }), (() => { const d = doc({ response: str }); const c = d.paths["/things"].post.responses["200"].content; c["text/plain"] = c["application/json"]; return d; })(), 0],
  ["response maxLength loosened", doc({ response: { ...str, maxLength: 10 } }), doc({ response: { ...str, maxLength: 20 } }), 1],
  ["response maxLength tightened", doc({ response: { ...str, maxLength: 10 } }), doc({ response: { ...str, maxLength: 5 } }), 0],
  ["response format changed", doc({ response: { ...str, format: "uuid" } }), doc({ response: { ...str, format: "date-time" } }), 1],
  ["response array item removed field", doc({ response: { type: "array", items: obj({ a: str }) } }), doc({ response: { type: "array", items: obj({}) } }), 1],

  // fail closed on constructs the walker does not model
  ["unknown keyword changed", doc({ response: { ...str, "x-new": 1, contentEncoding: "base64" } }), doc({ response: { ...str, contentEncoding: "base32" } }), 1],
  ["oneOf variant added", doc({ response: { oneOf: [str] } }), doc({ response: { oneOf: [str, int] } }), 1],
  ["oneOf variant changed", doc({ response: { oneOf: [str, int] } }), doc({ response: { oneOf: [str, str] } }), 1],
  ["oneOf unchanged", doc({ response: { oneOf: [str, int] } }), doc({ response: { oneOf: [str, int] } }), 0],
  ["oneOf appears (type and shape both reported)", doc({ response: str }), doc({ response: { oneOf: [str, int] } }), 2],
  ["unknown keyword unchanged", doc({ response: { ...str, contentEncoding: "base64" } }), doc({ response: { ...str, contentEncoding: "base64" } }), 0],
];

for (const [name, before, after, expected] of cases) {
  test(name, () => {
    const breaks = diffContracts(before, after);
    assert.equal(breaks.length, expected, JSON.stringify(breaks));
    if (expected > 0) for (const message of breaks) assert.match(message, /^#\//, "break names a JSON path");
  });
}

test("$ref is resolved on both sides and shared schemas are checked", () => {
  const withRef = (properties) => {
    const d = doc({ response: { $ref: "#/components/schemas/Thing" } });
    d.components.schemas.Thing = obj(properties);
    return d;
  };
  assert.equal(diffContracts(withRef({ a: str }), withRef({ a: str, b: str })).length, 0);
  const breaks = diffContracts(withRef({ a: str, b: str }), withRef({ a: str }));
  assert.equal(breaks.length, 1);
  assert.match(breaks[0], /properties\/b/);
});

test("a $ref to a component renamed on one side is followed, not compared by name", () => {
  const a = doc({ response: { $ref: "#/components/schemas/Old" } });
  a.components.schemas.Old = obj({ a: str });
  const b = doc({ response: { $ref: "#/components/schemas/New" } });
  b.components.schemas.New = obj({ a: str });
  assert.equal(diffContracts(a, b).length, 0);
});

test("recursive schemas terminate", () => {
  const make = (extra) => {
    const d = doc({ response: { $ref: "#/components/schemas/Node" } });
    d.components.schemas.Node = obj({ child: { $ref: "#/components/schemas/Node" }, ...extra });
    return d;
  };
  assert.equal(diffContracts(make({ a: str }), make({ a: str })).length, 0);
  assert.equal(diffContracts(make({ a: str }), make({})).length, 1);
});

test("parameter and request body $refs are resolved", () => {
  const make = (required) => {
    const d = doc({ parameters: [{ $ref: "#/components/parameters/Q" }] });
    d.components.parameters = { Q: { name: "q", in: "query", required, schema: str } };
    return d;
  };
  assert.equal(diffContracts(make(false), make(true)).length, 1);
});

test("the v0.1.0 contract passes against the current v1 document", (t) => {
  let previous;
  try {
    previous = execFileSync("git", ["show", "v0.1.0:web/openapi/v1.json"], { cwd: root, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] });
  } catch {
    t.skip("tag v0.1.0 is not available in this checkout");
    return;
  }
  const current = JSON.parse(readFileSync(resolve(root, "web/openapi/v1.json"), "utf8"));
  assert.deepEqual(diffContracts(JSON.parse(previous), current), []);
});
