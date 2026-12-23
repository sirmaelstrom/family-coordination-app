<script lang="ts">
  // Footer. Mirrors MainLayout.razor's footer: Privacy · Terms · ©.
  // Privacy/Terms are the still server-side static Razor pages at the site root,
  // so these are root links (NOT base-prefixed SPA routes).
  const year = new Date().getFullYear();
</script>

<footer class="sh-footer">
  <a class="sh-footer-link" href="/privacy">Privacy Policy</a>
  <a class="sh-footer-link" href="/terms">Terms of Service</a>
  <span class="sh-footer-copy">© {year} sirmaelstrom</span>
</footer>

<style>
  .sh-footer {
    display: flex;
    min-height: 48px;
    justify-content: center;
    align-items: center;
    flex-wrap: wrap;
    gap: 0 20px;
    padding: 0 16px;
    color: var(--color-text-muted);
    font-size: 0.8125rem;
  }
  .sh-footer-link {
    padding: 14px 0;
    color: inherit;
    text-decoration: none;
  }
  .sh-footer-link:hover {
    text-decoration: underline;
  }
</style>
