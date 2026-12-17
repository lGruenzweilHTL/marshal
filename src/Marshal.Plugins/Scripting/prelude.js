// Builds the sandbox from Marshal's side: replaces built-in functions that recurse or grow without a limit check, and
// creates the `marshal` object. Runs before the plugin's script and keeps every original it needs in local variables.
(function (host, settingsJson, language, timeZone, maxText, maxResult, maxDepth) {
  'use strict';

  const { keys, freeze, defineProperty, getOwnPropertyNames, getPrototypeOf } = Object;
  const { isArray } = Array;
  const parse = JSON.parse;
  const quote = JSON.stringify; // only ever called with a text
  const call = Function.prototype.call;
  const uncurry = fn => call.bind(fn);
  const indexOf = uncurry(String.prototype.indexOf);
  const slice = uncurry(String.prototype.slice);
  const toUpperCase = uncurry(String.prototype.toUpperCase);
  const test = uncurry(RegExp.prototype.test);
  const toIso = uncurry(Date.prototype.toISOString);

  const tooLong = () => host.limit('built a text that is too long');
  const tooDeep = () => host.limit('used a value that is nested too deeply');
  const replace = (target, name, value) => defineProperty(target, name, { value, writable: true, configurable: true, enumerable: false });

  // JSON: one writer for results, request bodies and JSON.stringify. Counts length and depth while it walks the value.

  const joinTexts = uncurry(Array.prototype.join);
  const write = (root, limit, exceeded) => {
    const out = [];
    let length = 0;
    const add = text => {
      length += text.length;
      if (length > limit) exceeded();
      out[out.length] = text;
    };
    const addQuoted = text => {
      if (text.length > limit) exceeded();
      add(quote(text));
    };
    const resolve = (value, key) => {
      if (value === null || typeof value !== 'object') return value;
      if (typeof value.toJSON === 'function') value = value.toJSON(key);
      return value instanceof String || value instanceof Number || value instanceof Boolean ? value.valueOf() : value;
    };
    const isWritten = value => value !== undefined && typeof value !== 'function' && typeof value !== 'symbol';
    const visit = (value, depth) => {
      if (depth > maxDepth) tooDeep();
      if (typeof value === 'string') return addQuoted(value);
      if (value === null || typeof value === 'boolean') return add(`${value}`);
      if (typeof value === 'number') return add(isFinite(value) ? `${value}` : 'null');
      if (isArray(value)) {
        add('[');
        for (let i = 0; i < value.length; i++) {
          if (i > 0) add(',');
          const item = resolve(value[i], `${i}`);
          if (isWritten(item)) visit(item, depth + 1);
          else add('null');
        }
        return add(']');
      }

      add('{');
      const names = keys(value);
      let first = true;
      for (let i = 0; i < names.length; i++) {
        const item = resolve(value[names[i]], names[i]);
        if (!isWritten(item)) continue;
        if (!first) add(',');
        first = false;
        addQuoted(names[i]);
        add(':');
        visit(item, depth + 1);
      }
      return add('}');
    };
    const value = resolve(root, '');
    if (!isWritten(value)) return undefined;
    visit(value, 0);
    return joinTexts(out, '');
  };

  replace(JSON, 'stringify', function stringify(value, replacer, space) {
    if (replacer != null || space != null) throw new TypeError('JSON.stringify takes only a value here.');
    return write(value, maxText, tooLong);
  });
  replace(JSON, 'parse', function (text, reviver) {
    if (reviver !== undefined) throw new TypeError('JSON.parse takes only a text here.');
    return parse(text);
  });

  // Arrays: text and flattening, with the nesting counted.

  const joining = [];
  let joined = 0;
  const join = (array, separator, textOf) => {
    for (let i = 0; i < joined; i++) if (joining[i] === array) return '';
    if (joined >= maxDepth) tooDeep();
    joining[joined++] = array;
    try {
      let out = '';
      const length = array.length >>> 0;
      for (let i = 0; i < length; i++) {
        const item = array[i];
        const text = item === null || item === undefined ? '' : textOf(item);
        if (out.length + text.length + separator.length > maxText) tooLong();
        out += i === 0 ? text : separator + text;
      }
      return out;
    } finally {
      joined--;
    }
  };
  const flatten = (array, depth, level, out) => {
    if (level > maxDepth) tooDeep();
    for (let i = 0; i < array.length; i++) {
      if (!(i in array)) continue;
      const item = array[i];
      if (depth > 0 && isArray(item)) flatten(item, depth - 1, level + 1, out);
      else out[out.length] = item;
    }
    return out;
  };
  const toText = item => `${item}`;
  replace(Array.prototype, 'join', function (separator) { return join(this, separator === undefined ? ',' : `${separator}`, toText); });
  replace(Array.prototype, 'toString', function () { return join(this, ',', toText); });
  replace(Array.prototype, 'toLocaleString', function () { return join(this, ',', item => `${item.toLocaleString()}`); });
  replace(Array.prototype, 'flat', function (depth) { return flatten(this, depth === undefined ? 1 : +depth || 0, 0, []); });

  // Texts: functions whose result can be far longer than their input.

  const expand = (template, parts) => {
    let end = parts.length - 1;
    const groups = typeof parts[end] === 'string' ? undefined : parts[end--];
    const input = parts[end--];
    const position = parts[end--];
    const match = parts[0];
    let out = '';
    let from = 0;
    for (;;) {
      const at = indexOf(template, '$', from);
      if (at < 0 || at === template.length - 1) return out + slice(template, from);
      out += slice(template, from, at);
      const next = template[at + 1];
      from = at + 2;
      if (next === '$') out += '$';
      else if (next === '&') out += match;
      else if (next === '`') out += slice(input, 0, position);
      else if (next === "'") out += slice(input, position + match.length);
      else if (next === '<' && groups !== undefined && indexOf(template, '>', from) > 0) {
        const close = indexOf(template, '>', from);
        const group = groups[slice(template, from, close)];
        out += group === undefined ? '' : `${group}`;
        from = close + 1;
      } else {
        const two = slice(template, at + 1, at + 3);
        const index = test(/^\d\d$/, two) && +two >= 1 && +two <= end ? two : next;
        if (test(/^\d\d?$/, index) && +index >= 1 && +index <= end) {
          out += parts[+index] ?? '';
          from = at + 1 + index.length;
        } else {
          out += '$';
          from = at + 1;
        }
      }
      if (out.length > maxText) tooLong();
    }
  };
  const bounded = replacement => {
    const isFunction = typeof replacement === 'function';
    const template = isFunction ? '' : `${replacement}`;
    const plain = !isFunction && indexOf(template, '$') < 0;
    let length = 0;
    return function (...parts) {
      const text = plain ? template : isFunction ? `${replacement(...parts)}` : expand(template, parts);
      length += text.length;
      if (length > maxText) tooLong();
      return text;
    };
  };
  for (const [target, name] of [[String.prototype, 'replace'], [String.prototype, 'replaceAll'], [RegExp.prototype, Symbol.replace]]) {
    const original = uncurry(target[name]);
    replace(target, name, function (first, second) { return original(this, first, bounded(second)); });
  }
  const exec = uncurry(RegExp.prototype.exec);
  const codePointAt = uncurry(String.prototype.codePointAt);
  replace(RegExp.prototype, Symbol.split, function (input, limit) {
    const text = `${input}`;
    const most = limit === undefined ? 4294967295 : limit >>> 0;
    const pattern = new RegExp(this.source, `${this.flags.replace('y', '').replace('g', '')}g`);
    const out = [];
    if (most === 0) return out;
    if (text === '') return exec(pattern, text) === null ? [text] : out;
    let last = 0;
    let length = 0;
    for (let found = exec(pattern, text); found !== null && found.index < text.length; found = exec(pattern, text)) {
      const end = found.index + found[0].length;
      if (end === last) {
        pattern.lastIndex = end + (pattern.unicode && codePointAt(text, end) > 0xffff ? 2 : 1);
        continue;
      }
      out[out.length] = slice(text, last, found.index);
      if (out.length === most) return out;
      for (let i = 1; i < found.length; i++) {
        length += found[i]?.length ?? 0;
        if (length > maxText) tooLong();
        out[out.length] = found[i];
        if (out.length === most) return out;
      }
      last = end;
      pattern.lastIndex = end;
    }
    out[out.length] = slice(text, last);
    return out;
  });
  replace(String.prototype, 'concat', function (...texts) {
    let out = `${this}`;
    for (let i = 0; i < texts.length; i++) {
      out += `${texts[i]}`;
      if (out.length > maxText) tooLong();
    }
    return out;
  });
  const limited = (fn, text, argument) => {
    if (text.length > maxText / 16) tooLong();
    return fn(text, argument);
  };
  const normalize = uncurry(String.prototype.normalize);
  const encode = encodeURIComponent;
  const decode = decodeURIComponent;
  replace(String.prototype, 'normalize', function (form) { return limited(normalize, `${this}`, form); });
  replace(globalThis, 'encodeURIComponent', function (text) { return limited(encode, `${text}`); });
  replace(globalThis, 'decodeURIComponent', function (text) { return limited(decode, `${text}`); });

  replace(RegExp.prototype, Symbol.match, function (input) {
    const text = `${input}`;
    if (!this.global) return exec(this, text);
    const out = [];
    this.lastIndex = 0;
    for (let found = exec(this, text); found !== null; found = exec(this, text)) {
      out[out.length] = found[0];
      if (found[0] === '') this.lastIndex += this.unicode && codePointAt(text, this.lastIndex) > 0xffff ? 2 : 1;
    }
    return out.length === 0 ? null : out;
  });
  const escape = RegExp.escape;
  replace(RegExp, 'escape', function (text) { return typeof text === 'string' ? limited(escape, text) : escape(text); });

  // Objects: listing the characters of a long text as properties takes over a hundred bytes each. The spread `{...text}`
  // and `for (const key in text)` are syntax and cannot be replaced.

  const keepLength = (wrapper, original) => defineProperty(wrapper, 'length', { value: original.length, configurable: true });
  const maxListed = 100000;
  const listable = value => {
    if ((typeof value === 'string' || value instanceof String) && value.length > maxListed) tooLong();
    return value;
  };
  for (const name of ['keys', 'values', 'entries', 'getOwnPropertyNames', 'getOwnPropertyDescriptors', 'assign', 'defineProperties', 'create', 'freeze', 'isFrozen', 'seal', 'isSealed']) {
    const original = Object[name];
    replace(Object, name, keepLength({ [name](...values) {
      for (let i = 0; i < values.length; i++) listable(values[i]);
      return original(...values);
    } }[name], original));
  }

  // Limits are checked before every statement, and a built-in function runs none: `sizes.map('x'.repeat, 'x')` would
  // allocate without end. As a script function, each call is checked.

  const apply = uncurry(Function.prototype.apply);
  const checked = (target, name) => {
    const original = target[name];
    const wrapper = { [name](...values) {
      const result = apply(original, this, values);
      return result;
    } }[name];
    replace(target, name, keepLength(wrapper, original));
  };
  const allocating = [
    [String.prototype, ['repeat', 'padStart', 'padEnd', 'slice', 'substring', 'substr', 'split', 'trim', 'trimStart', 'trimEnd', 'toUpperCase', 'toLowerCase', 'toLocaleUpperCase', 'toLocaleLowerCase', 'toWellFormed']],
    [Array.prototype, ['slice', 'splice', 'concat', 'map', 'filter', 'flatMap', 'toSorted', 'toReversed', 'toSpliced', 'with']],
    [Set.prototype, ['union', 'intersection', 'difference', 'symmetricDifference']],
    [Array, ['from', 'of']],
    [Object, ['fromEntries', 'groupBy']],
    [Map, ['groupBy']],
    [Function.prototype, ['call', 'apply']],
  ];
  for (const [target, names] of allocating) for (const name of names) if (typeof target[name] === 'function') checked(target, name);

  // Functions that lead back to types the allowlist removed, or that nest without a limit.

  const iterator = getPrototypeOf(getPrototypeOf([][Symbol.iterator]()));
  for (const name of getOwnPropertyNames(iterator)) delete iterator[name];
  delete Array.fromAsync;
  delete String.raw;
  delete Date.prototype.toTemporalInstant;

  // marshal

  const onlyKeys = (options, allowed) => {
    if (options === null || typeof options !== 'object') throw new TypeError('The request options must be an object.');
    for (const key of keys(options)) {
      let known = false;
      for (let i = 0; i < allowed.length; i++) known ||= allowed[i] === key;
      if (!known) throw new TypeError(`Unknown request option '${key}'. Allowed are: ${join(allowed, ', ', toText)}.`);
    }
  };
  const pairs = values => {
    const out = [];
    const add = (key, value) => {
      if (value !== undefined && value !== null) out[out.length] = [key, `${value}`];
    };
    for (const key of keys(listable(values ?? {}))) {
      const value = values[key];
      if (isArray(value)) for (let i = 0; i < value.length; i++) add(key, value[i]);
      else add(key, value);
    }
    return out;
  };
  const send = (connection, options) => {
    const bodies = ['json', 'form', 'text'].filter(kind => options[kind] !== undefined);
    if (bodies.length > 1) throw new TypeError('A request has only one of json, form and text.');
    const request = {
      connection: `${connection}`,
      method: toUpperCase(`${options.method ?? 'GET'}`),
      path: `${options.path ?? ''}`,
      query: pairs(options.query),
      accept: options.accept === undefined ? undefined : `${options.accept}`,
      form: bodies[0] === 'form' ? pairs(options.form) : undefined,
      json: bodies[0] === 'json' ? write(options.json, maxText, tooLong) : undefined,
      text: bodies[0] === 'text' ? `${options.text}` : undefined,
    };
    const { status, contentType, body } = host.send(write(request, maxText, tooLong));
    return freeze({
      status,
      ok: status >= 200 && status < 300,
      contentType,
      text: () => body,
      json: () => parse(body),
    });
  };

  // Jint drops the frame of a function that ends with `return f()`. The line in the log is read from the frames, so
  // functions that may throw keep theirs.
  const marshal = freeze({
    http: freeze({
      get(connection, path, options = {}) {
        onlyKeys(options, ['query', 'accept']);
        const response = send(connection, { path, query: options.query, accept: options.accept });
        return response;
      },
      request(connection, options) {
        onlyKeys(options, ['method', 'path', 'query', 'accept', 'json', 'form', 'text']);
        const response = send(connection, options);
        return response;
      },
    }),
    settings: freeze(parse(settingsJson)),
    language,
    timeZone,
    now: () => host.now(),
    log: text => host.log(`${text}`),
    fail: (code, message) => host.fail(`${code}`, `${message ?? ''}`),
  });

  return (tool, argumentsJson) => {
    const result = tool(parse(argumentsJson), marshal);
    if (typeof result === 'string') return result;
    host.writing();
    return write(result, maxResult, host.tooLarge) ?? 'done';
  };
})
