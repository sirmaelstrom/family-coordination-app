// See https://svelte.dev/docs/kit/types#app.d.ts
declare global {
  namespace App {
    // interface Error {}
    // interface Locals {}
    // interface PageData {}
    interface PageState {
      /** The sheets open at this history step, bottom first, joined by "/" (#lib/shared/back-closes.svelte.ts). */
      open?: string;
    }
    // interface Platform {}
  }
}

export {};
