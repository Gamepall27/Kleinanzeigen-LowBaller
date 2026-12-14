import { AI_BUSY_STATES, type AiStatus } from '../shared/types';

export interface AiReadinessClient {
  aiWarmup(): Promise<AiStatus>;
  aiStatus(): Promise<AiStatus>;
}

export interface AiReadinessOptions {
  intervalMs?: number;
  /** Long enough for a first model download of several GB. */
  timeoutMs?: number;
  now?: () => number;
  sleep?: (ms: number) => Promise<void>;
}

/**
 * Before the first analysis that needs the backend: asks the server to bring its AI up (start Ollama and load the
 * model, or check the Anthropic key) and waits while it is busy, reporting each status for the "AI is starting"
 * notice. Never fails: an old backend without these endpoints, an unreachable server or an AI error simply end the
 * wait, and the analysis itself reports what went wrong (or runs without AI).
 */
export class AiReadiness {
  private running: Promise<AiStatus | null> | null = null;
  private readonly options: Required<AiReadinessOptions>;

  constructor(options: AiReadinessOptions = {}) {
    this.options = {
      intervalMs: options.intervalMs ?? 1500,
      timeoutMs: options.timeoutMs ?? 20 * 60_000,
      now: options.now ?? (() => Date.now()),
      sleep: options.sleep ?? ((ms) => new Promise((resolve) => setTimeout(resolve, ms))),
    };
  }

  /** Concurrent callers share one wait. */
  ensureReady(client: AiReadinessClient, onProgress: (status: AiStatus | null) => void): Promise<AiStatus | null> {
    this.running ??= this.wait(client, onProgress).finally(() => {
      this.running = null;
    });
    return this.running;
  }

  private async wait(client: AiReadinessClient, onProgress: (status: AiStatus | null) => void): Promise<AiStatus | null> {
    let status: AiStatus;
    try {
      status = await client.aiWarmup();
    } catch {
      return null;
    }

    const start = this.options.now();
    try {
      while (AI_BUSY_STATES.has(status.state) && this.options.now() - start < this.options.timeoutMs) {
        onProgress(status);
        await this.options.sleep(this.options.intervalMs);
        try {
          status = await client.aiStatus();
        } catch {
          break;
        }
      }
    } finally {
      onProgress(null);
    }

    return status;
  }
}
