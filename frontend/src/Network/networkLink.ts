export function networkLink(name: string): string {
  return `/network?name=${encodeURIComponent(name)}`;
}
