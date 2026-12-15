<script setup lang="ts">
import { computed } from 'vue'
import '../artifacts/highlighting/syntax.css'
import { highlight } from '../artifacts/highlighting/highlighter'
import { languageForAlias } from '../artifacts/highlighting/languages'
import { lineHtml } from '../artifacts/highlighting/render'

/**
 * A plain textarea with the existing code highlighter drawn behind it: the textarea keeps the caret, selection and
 * accessibility, the overlay only colors. Lines with a problem are marked. The extension of `path` picks the language
 * (YAML and Markdown for config files).
 */
const props = defineProps<{ path: string; label: string; readonly?: boolean; invalidLines?: readonly number[]; describedBy?: string }>()
const model = defineModel<string>({ required: true })

const language = computed(() => languageForAlias(props.path.split('.').pop() ?? ''))
// One entry per line, the last one empty after a final newline so the overlay is as tall as the textarea.
const lines = computed(() => {
  const text = model.value.replace(/\r\n/g, '\n').split('\n')
  const spans = language.value ? highlight(language.value, text) : []
  return text.map((line, index) => ({ number: index + 1, html: lineHtml(line, spans[index] ?? []) || ' ' }))
})
const invalid = computed(() => new Set(props.invalidLines ?? []))
</script>

<template>
  <div class="raw">
    <div class="sizer">
      <!-- eslint-disable vue/no-v-html -- lineHtml escapes the text; only token spans are markup -->
      <pre class="layer t-mono" data-test="highlight" aria-hidden="true"><span v-for="line in lines" :key="line.number" class="line" :class="{ invalid: invalid.has(line.number) }" :data-line="line.number" v-html="line.html" /></pre>
      <!-- eslint-enable vue/no-v-html -->
      <textarea
        v-model="model"
        class="input t-mono"
        data-test="editor"
        :aria-label="label"
        :aria-describedby="describedBy"
        :aria-invalid="invalid.size > 0 || undefined"
        :readonly="readonly"
        spellcheck="false"
        autocapitalize="off"
        autocomplete="off"
        wrap="off"
      />
    </div>
  </div>
</template>

<style scoped>
.raw {
  --gutter: calc(5ch + var(--space-3));
  max-height: 70vh;
  min-height: 240px;
  overflow: auto;
  border: 1px solid var(--line-strong);
  border-radius: var(--radius-md);
  background: var(--surface);
}
.raw:focus-within {
  border-color: var(--focus);
  box-shadow: 0 0 0 1px var(--focus);
}
.sizer {
  position: relative;
  min-width: max-content;
  min-height: 240px;
}
.layer,
.input {
  margin: 0;
  padding: var(--space-3) var(--space-3) var(--space-3) var(--gutter);
  border: 0;
  font: var(--text-mono);
  line-height: 1.5;
  tab-size: 4;
  white-space: pre;
}
.layer {
  min-width: 100%;
  pointer-events: none;
  color: var(--ink);
}
.line {
  display: block;
  position: relative;
  min-height: 1.5em;
}
.line::before {
  content: attr(data-line);
  position: absolute;
  left: calc(var(--space-3) - var(--gutter));
  width: calc(var(--gutter) - var(--space-3) * 1.5);
  text-align: right;
  color: var(--ink-3);
  user-select: none;
}
.line.invalid {
  background: var(--danger-soft);
  box-shadow: -3px 0 0 var(--danger);
}
.input {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  resize: none;
  overflow: hidden;
  background: transparent;
  color: transparent;
  caret-color: var(--ink);
  outline: none;
}
.input::selection {
  background: var(--accent-soft);
}
</style>
