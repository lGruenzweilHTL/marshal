// Contract gate: fails when a published API version got a breaking change since the latest release tag.
//
// Usage: node scripts/check-contract.mjs [--base <ref>] [--current <dir>]
//   --base <ref>     compare against this git ref instead of the latest `v*` tag
//   --current <dir>  folder with the current v<major>.json documents (default web/openapi; CI passes the fresh
//                    output of `marshal --export-openapi-dir`)
// Without a release tag there is nothing to compare and the gate passes. Versions that did not exist at the base pass.
// Only breaking changes are reported; additions are allowed. Anything the walker does not model and that changed counts
// as breaking (fail closed), so a person decides.

import { execFileSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const IGNORED = new Set(["description", "summary", "example", "examples", "title", "deprecated", "default", "externalDocs", "xml"]);
const HANDLED = new Set([
  "$ref", "type", "nullable", "enum", "const", "format", "properties", "required", "items", "additionalProperties",
  "allOf", "oneOf", "anyOf", "pattern", "minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems",
  "minProperties", "maxProperties", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "uniqueItems",
]);
const LOWER_BOUNDS = ["minLength", "minimum", "minItems", "minProperties", "exclusiveMinimum"];
const UPPER_BOUNDS = ["maxLength", "maximum", "maxItems", "maxProperties", "exclusiveMaximum"];
const METHODS = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

const pointer = (path) => "#/" + path.map((part) => String(part).replaceAll("~", "~0").replaceAll("/", "~1")).join("/");
const isSuccess = (status) => /^2(\d\d|XX)$/i.test(status);
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

/** Breaking changes from `before` to `after` (two OpenAPI documents), each as a message starting with a JSON pointer. */
export function diffContracts(before, after) {
  const breaks = [];
  const seen = new Set();
  const report = (path, message) => breaks.push(`${pointer(path)}: ${message}`);

  function resolveRef(document, node) {
    let hops = 0;
    while (node && typeof node === "object" && typeof node.$ref === "string") {
      if (!node.$ref.startsWith("#/") || ++hops > 50) return { node: {}, ref: node.$ref };
      node = node.$ref.slice(2).split("/").map((s) => s.replaceAll("~1", "/").replaceAll("~0", "~")).reduce((n, key) => n?.[key], document);
    }
    return { node: node ?? {}, ref: undefined };
  }
  const deref = (document, node) => resolveRef(document, node).node;

  function typesOf(schema) {
    const raw = schema.type === undefined ? [] : [].concat(schema.type);
    if (schema.nullable === true && raw.length > 0) raw.push("null");
    return new Set(raw);
  }
  // Does a value of type `narrow` always fit type `wide`? (integer is a number)
  const fits = (narrow, wide) => narrow === wide || (narrow === "integer" && wide === "number");

  // `request`: the new schema must accept everything the old one did. Otherwise the new schema must not produce
  // anything the old one promised not to.
  function schemas(path, oldRaw, newRaw, request) {
    const key = `${request}|${oldRaw?.$ref ?? pointer(path)}|${newRaw?.$ref ?? pointer(path)}`;
    if ((oldRaw?.$ref || newRaw?.$ref) && seen.has(key)) return;
    seen.add(key);
    const o = deref(before, oldRaw);
    const n = deref(after, newRaw);

    const oldTypes = typesOf(o);
    const newTypes = typesOf(n);
    if (oldTypes.size > 0 || newTypes.size > 0) {
      const [narrow, wide] = request ? [oldTypes, newTypes] : [newTypes, oldTypes];
      if (narrow.size === 0 && wide.size > 0 && !request) report(path, `type ${[...wide]} no longer declared`);
      else if (wide.size === 0 && narrow.size > 0 && request) report(path, `type ${[...narrow]} no longer declared`);
      else if (![...narrow].every((t) => [...wide].some((w) => fits(t, w))))
        report(path, `type changed from ${[...oldTypes].join("|") || "any"} to ${[...newTypes].join("|") || "any"}`);
    }

    if (o.format !== n.format) report(path, `format changed from ${o.format ?? "none"} to ${n.format ?? "none"}`);

    if (o.const !== undefined || n.const !== undefined) {
      if (!same(o.const, n.const)) report(path, "const changed");
    }
    if (request && o.enum && (!n.enum || !o.enum.every((v) => n.enum.some((w) => same(v, w))))) {
      report(path, `enum value removed from request (${o.enum.filter((v) => !n.enum?.some((w) => same(v, w))).join(", ")})`);
    } else if (request && !o.enum && n.enum) {
      report(path, "request now limited to an enum");
    }

    for (const key of request ? LOWER_BOUNDS : UPPER_BOUNDS) bound(path, key, o, n, request ? "tightened" : "loosened", request ? 1 : -1);
    for (const key of request ? UPPER_BOUNDS : LOWER_BOUNDS) bound(path, key, o, n, request ? "tightened" : "loosened", request ? -1 : 1);
    if (o.pattern !== n.pattern && (request ? n.pattern !== undefined : o.pattern !== undefined)) report(path, "pattern changed");
    if (o.multipleOf !== n.multipleOf) report(path, "multipleOf changed");
    if (o.uniqueItems !== n.uniqueItems && (request ? n.uniqueItems : o.uniqueItems)) report(path, "uniqueItems changed");

    properties(path, o, n, request);

    if (o.items !== undefined || n.items !== undefined) {
      if (o.items && n.items) schemas([...path, "items"], o.items, n.items, request);
      else report([...path, "items"], "items added or removed");
    }
    additional(path, o, n, request);

    for (const keyword of ["allOf", "oneOf", "anyOf"]) {
      if (o[keyword] === undefined && n[keyword] === undefined) continue;
      if (!Array.isArray(o[keyword]) || !Array.isArray(n[keyword]) || o[keyword].length !== n[keyword].length)
        report([...path, keyword], `${keyword} changed shape`);
      else o[keyword].forEach((variant, i) => schemas([...path, keyword, i], variant, n[keyword][i], request));
    }

    for (const keyword of new Set([...Object.keys(o), ...Object.keys(n)]))
      if (!HANDLED.has(keyword) && !IGNORED.has(keyword) && !keyword.startsWith("x-") && !same(o[keyword], n[keyword]))
        report([...path, keyword], `unmodelled keyword '${keyword}' changed`);
  }

  function bound(path, key, o, n, verb, direction) {
    const [from, to] = [o[key], n[key]];
    if (from === to) return;
    // direction 1: a larger value (minimum) or any new value is tighter; -1: a smaller value (maximum) is tighter.
    // Tightening breaks requests, loosening breaks responses: `verb` says which one the caller looks for.
    const tighter = to !== undefined && (from === undefined || (direction === 1 ? to > from : to < from));
    const looser = from !== undefined && (to === undefined || (direction === 1 ? to < from : to > from));
    if (verb === "tightened" ? tighter : looser) report(path, `${key} ${verb} (${from ?? "none"} to ${to ?? "none"})`);
  }

  function properties(path, o, n, request) {
    const oldProps = o.properties ?? {};
    const newProps = n.properties ?? {};
    const oldRequired = new Set(o.required ?? []);
    const newRequired = new Set(n.required ?? []);
    for (const name of Object.keys(oldProps)) {
      const propPath = [...path, "properties", name];
      if (!(name in newProps)) report(propPath, `property '${name}' removed`);
      else schemas(propPath, oldProps[name], newProps[name], request);
    }
    if (request) {
      for (const name of newRequired)
        if (!oldRequired.has(name))
          report([...path, "required"], name in oldProps ? `property '${name}' became required` : `new required property '${name}'`);
    } else {
      for (const name of oldRequired) if (!newRequired.has(name)) report([...path, "required"], `property '${name}' is no longer required`);
    }
  }

  function additional(path, o, n, request) {
    const [from, to] = [o.additionalProperties, n.additionalProperties];
    if (same(from, to)) return;
    const asSchema = (v) => (v === undefined || v === true ? {} : v);
    if (typeof from === "object" && typeof to === "object") schemas([...path, "additionalProperties"], from, to, request);
    else if (request ? to === false : from === false || from === undefined) report([...path, "additionalProperties"], "additionalProperties changed");
    else if (typeof asSchema(from) === "object" && typeof asSchema(to) === "object" && (from === undefined) !== (to === undefined))
      report([...path, "additionalProperties"], "additionalProperties changed");
  }

  function parameters(path, oldOp, newOp, oldItem, newItem) {
    const collect = (document, ...lists) => {
      const map = new Map();
      for (const list of lists)
        for (const raw of list ?? []) {
          const p = deref(document, raw);
          map.set(`${p.in}:${p.name}`, p);
        }
      return map;
    };
    const oldParams = collect(before, oldItem.parameters, oldOp.parameters);
    const newParams = collect(after, newItem.parameters, newOp.parameters);
    for (const [key, p] of oldParams) {
      const q = newParams.get(key);
      const at = [...path, "parameters", key];
      if (!q) report(at, `parameter '${key}' removed`);
      else {
        if (q.required && !p.required) report(at, `parameter '${key}' became required`);
        if (p.schema || q.schema) schemas([...at, "schema"], p.schema ?? {}, q.schema ?? {}, true);
      }
    }
    for (const [key, q] of newParams)
      if (!oldParams.has(key) && q.required) report([...path, "parameters", key], `new required parameter '${key}'`);
  }

  function content(path, oldContent, newContent, request) {
    for (const [type, media] of Object.entries(oldContent ?? {})) {
      const at = [...path, "content", type];
      if (!newContent?.[type]) report(at, `media type '${type}' removed`);
      else if (media.schema || newContent[type].schema) schemas([...at, "schema"], media.schema ?? {}, newContent[type].schema ?? {}, request);
    }
  }

  for (const [route, oldItem] of Object.entries(before.paths ?? {})) {
    const newItem = after.paths?.[route];
    if (!newItem) {
      report(["paths", route], "path removed");
      continue;
    }
    for (const method of METHODS) {
      const oldOp = oldItem[method];
      if (!oldOp) continue;
      const path = ["paths", route, method];
      const newOp = newItem[method];
      if (!newOp) {
        report(path, `operation ${method.toUpperCase()} ${route} removed`);
        continue;
      }

      parameters(path, oldOp, newOp, oldItem, newItem);

      const oldBody = oldOp.requestBody ? deref(before, oldOp.requestBody) : undefined;
      const newBody = newOp.requestBody ? deref(after, newOp.requestBody) : undefined;
      if (oldBody && !newBody) report([...path, "requestBody"], "request body removed");
      else if (newBody && newBody.required && !oldBody?.required) report([...path, "requestBody"], "request body became required");
      else if (oldBody && newBody) content([...path, "requestBody"], oldBody.content, newBody.content, true);

      for (const [status, rawResponse] of Object.entries(oldOp.responses ?? {})) {
        if (!isSuccess(status)) continue;
        const at = [...path, "responses", status];
        const newResponse = newOp.responses?.[status];
        if (!newResponse) report(at, `success status ${status} removed`);
        else content(at, deref(before, rawResponse).content, deref(after, newResponse).content, false);
      }
    }
  }
  return breaks;
}

function git(args, cwd) {
  return execFileSync("git", args, { cwd, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] }).trim();
}

/** Runs the gate; returns the process exit code (0 pass, 1 breaking changes, 2 usage or environment problem). */
export function run(argv, root, out = console) {
  let base;
  let current = "web/openapi";
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--base" && argv[i + 1]) base = argv[++i];
    else if (argv[i] === "--current" && argv[i + 1]) current = argv[++i];
    else {
      out.error("Usage: node scripts/check-contract.mjs [--base <ref>] [--current <dir>]");
      return 2;
    }
  }

  if (!base) {
    try {
      base = git(["describe", "--tags", "--abbrev=0", "--match", "v*"], root);
    } catch {
      out.log("No release tag yet: nothing to compare. Contract gate passes.");
      return 0;
    }
  }

  let files;
  try {
    files = git(["ls-tree", "--name-only", base, "web/openapi/"], root).split("\n").filter((f) => /\/v\d+\.json$/.test(f));
  } catch (error) {
    out.error(`Cannot read web/openapi at ${base}: ${error.stderr ?? error.message}`);
    return 2;
  }

  let failed = false;
  for (const file of files) {
    const name = file.split("/").pop();
    const version = name.replace(".json", "");
    const currentFile = resolve(root, current, name);
    if (!existsSync(currentFile)) {
      out.error(`API ${version}: published at ${base} but missing now (${currentFile}).`);
      failed = true;
      continue;
    }
    const breaks = diffContracts(JSON.parse(git(["show", `${base}:${file}`], root)), JSON.parse(readFileSync(currentFile, "utf8")));
    if (breaks.length === 0) {
      out.log(`API ${version}: compatible with ${base}.`);
      continue;
    }
    failed = true;
    out.error(`API ${version}: ${breaks.length} breaking change(s) since ${base}:`);
    for (const message of breaks) out.error(`  ${message}`);
  }
  if (failed) out.error("A published API version must stay compatible. Add a new API version for a breaking change.");
  return failed ? 1 : 0;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  process.exitCode = run(process.argv.slice(2), resolve(dirname(fileURLToPath(import.meta.url)), ".."));
}
