export function networkPath(name: string): string {
  return `/network/${encodeURIComponent(name)}`;
}
