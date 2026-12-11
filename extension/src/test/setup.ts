// Minimal chrome API stub for unit tests.
const storage = new Map<string, unknown>();

const area = {
  get: async (keys: string | string[] | null) => {
    if (keys === null) return Object.fromEntries(storage);
    const list = Array.isArray(keys) ? keys : [keys];
    return Object.fromEntries(list.filter((k) => storage.has(k)).map((k) => [k, storage.get(k)]));
  },
  set: async (items: Record<string, unknown>) => {
    Object.entries(items).forEach(([k, v]) => storage.set(k, v));
  },
  remove: async (keys: string | string[]) => {
    (Array.isArray(keys) ? keys : [keys]).forEach((k) => storage.delete(k));
  },
};

(globalThis as unknown as { chrome: unknown }).chrome = {
  storage: { sync: area, local: area, onChanged: { addListener: () => {}, removeListener: () => {} } },
  runtime: { id: 'test', sendMessage: async () => ({ ok: false, error: 'not available in tests' }) },
};
