/**
 * Tiny classname helper — keeps component class lists readable.
 */
export function cx(...classes: Array<string | false | null | undefined>): string {
  return classes.filter(Boolean).join(' ');
}
