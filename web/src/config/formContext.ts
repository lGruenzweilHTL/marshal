import type { InjectionKey, Ref } from 'vue'
import type { ConfigValueSource } from './configPatch'

/** What every field of one schema form shares: read-only state, raw-only paths, secrets and value sources. */
export interface FormContext {
  readonly readonly: Readonly<Ref<boolean>>
  readonly rawOnly: Readonly<Ref<readonly string[]>>
  /** Names of the instance secrets, for the secret name widget. */
  readonly secrets: Readonly<Ref<readonly string[]>>
  /** `marshal.yaml` only: where each value comes from. */
  readonly sources: Readonly<Ref<readonly ConfigValueSource[] | null>>
  openRaw(): void
  addSecret(name: string): void
}

export const formKey: InjectionKey<FormContext> = Symbol('configForm')
