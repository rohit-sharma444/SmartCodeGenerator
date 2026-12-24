// vscode-extension/src/engineStarter.ts
import type { BuildResult } from './engineLauncher';

export interface EngineStarterOptions {
  /** Builds the engine from a checkout. */
  build: (root: string) => Promise<BuildResult>;
  /** Launches what was built. */
  start: () => void;
  /** Replaces a running engine with a new process of the same build. */
  restart: () => void;
  /** A build has begun. */
  onBuilding: () => void;
  onBuildFailed: (message: string) => void;
}

/** What a restart did, so the panel can say it. */
export type RestartOutcome = 'already-starting' | 'rebuilding' | 'restarted';

/**
 * Builds the engine and then launches it, and decides what "restart" means at each point.
 *
 * Kept apart from extension.ts, which needs the `vscode` module and so cannot be loaded by a test.
 */
export class EngineStarter {
  private _building = false;

  /** Whether the last build succeeded, so that what is on disk is safe to launch again. */
  private built = false;

  /** Counts builds: one that finishes after a newer one began, or after cancel, starts nothing. */
  private run = 0;

  constructor(private readonly opts: EngineStarterOptions) {}

  get building(): boolean {
    return this._building;
  }

  async start(root: string): Promise<void> {
    const run = ++this.run;
    this._building = true;
    this.built = false;
    this.opts.onBuilding();

    const result = await this.opts.build(root);
    if (run !== this.run) return;

    this._building = false;
    if (!result.ok) {
      this.opts.onBuildFailed(result.message);
      return;
    }
    this.built = true;
    this.opts.start();
  }

  /**
   * Never launches a DLL the last build did not produce. While a build runs, the old one would
   * start and hold the file being written; after a failed build it is stale (see buildEngine), and
   * building again is what the user wants once the error is fixed.
   */
  restart(root: string): RestartOutcome {
    if (this._building) return 'already-starting';

    if (!this.built) {
      void this.start(root);
      return 'rebuilding';
    }

    this.opts.restart();
    return 'restarted';
  }

  /** Forgets a build still running, for when the extension closes. */
  cancel(): void {
    this.run++;
    this._building = false;
    this.built = false;
  }
}
