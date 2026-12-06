export function getBrowserTimeZone() {
    try {
        return globalThis.Intl?.DateTimeFormat().resolvedOptions().timeZone ?? null;
    } catch {
        return null;
    }
}
