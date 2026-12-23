/** A view with a download of its own, so a page can open without it. */
export class Later<View> {
  view = $state.raw<View | null>(null);
  /** The last try did not get it. */
  failed = $state(false);
  #trying = false;
  readonly #get: () => Promise<{ default: View }>;

  constructor(get: () => Promise<{ default: View }>) {
    this.#get = get;
  }

  async load(): Promise<void> {
    if (this.view || this.#trying) return;
    this.#trying = true;
    this.failed = false;
    try {
      this.view = (await this.#get()).default;
    } catch {
      this.failed = true;
    } finally {
      this.#trying = false;
    }
  }
}
