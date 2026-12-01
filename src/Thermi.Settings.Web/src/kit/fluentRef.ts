import type { Ref } from 'react';

/**
 * A ref as Fluent's components take it. Fluent infers their element's type from props that React 19's types no longer
 * carry a ref in, so it types every ref as `Ref<never>`; the element is still the one each wrapper names.
 * Fluent's slots merge refs and drop what a ref returns, so a React 19 ref cleanup never runs through them: what a ref
 * would start, as an observer, is started and stopped in an effect instead, as `useMeasured` does.
 */
export function fluentRef<T>(ref: Ref<T> | undefined): Ref<never> | undefined {
  return ref as Ref<never> | undefined;
}
