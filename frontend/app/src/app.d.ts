// See https://svelte.dev/docs/kit/types#app.d.ts
declare global {
  namespace App {
    // interface Error {}
    // interface Locals {}
    // interface PageData {}
    interface PageState {
      /** Which sheet this history step was added for (#lib/shared/back-closes.svelte.ts). */
      open?: string;
    }
    // interface Platform {}
  }
}

export {};
