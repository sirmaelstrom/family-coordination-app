<script lang="ts">
  // An address the app doesn't have, or a page that failed to start. The bar stays, so there is always a way on.
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
</script>

<div class="nothing">
  {#if page.status === 404}
    <b>Not Found</b>
    <p>Sorry, the content you are looking for does not exist.</p>
  {:else}
    <b>Something went wrong. Please try again.</b>
  {/if}
  <a class="b-plain" href={resolve('/')}>Back to Home</a>
</div>

<style>
  .nothing {
    padding: 28px 24px;
  }
  @media (max-width: 959.98px) {
    .nothing {
      padding: 20px 16px;
    }
  }
</style>
