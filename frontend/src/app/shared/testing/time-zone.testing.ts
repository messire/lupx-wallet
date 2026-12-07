/**
 * Switches the time zone of the test process (Node re-reads `TZ` on assignment) — for «day boundary» specs that must
 * behave the same on a developer machine and in CI regardless of the host zone. Returns the restore function.
 */
export function useTimeZone(timeZone: string): () => void {
  const env = (globalThis as unknown as { process: { env: Record<string, string | undefined> } }).process.env;
  const original = env['TZ'];
  env['TZ'] = timeZone;
  return () => {
    if (original === undefined) {
      delete env['TZ'];
    } else {
      env['TZ'] = original;
    }
  };
}
