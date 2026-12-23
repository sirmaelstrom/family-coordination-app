<script lang="ts" module>
  // The one icon set: 24×24, a single rounded line, `currentColor`. A name maps to one or more paths.
  export type IconName =
    | 'home'
    | 'chores'
    | 'shopping'
    | 'meals'
    | 'recipes'
    | 'settings'
    | 'people'
    | 'connections'
    | 'feedback'
    | 'admin'
    | 'light'
    | 'dark'
    | 'logout'
    | 'chevron'
    | 'back'
    | 'edit'
    | 'delete'
    | 'add'
    | 'minus'
    | 'check'
    | 'close'
    | 'search'
    | 'more'
    | 'note'
    | 'clock'
    | 'link'
    | 'heart'
    | 'copy'
    | 'basket'
    | 'calendar'
    | 'filter';

  const PATHS: Record<IconName, string> = {
    // a plate with a fork and knife
    home: 'M12 7.2a4.8 4.8 0 1 0 0 9.6 4.8 4.8 0 0 0 0-9.6M3.6 4v4.2a1.9 1.9 0 0 0 3.8 0V4M5.5 10.2V20M20.4 20V4c-1.9 1-2.9 3.2-2.9 6v3h2.9',
    chores: 'M4 6.5l1.6 1.6L8.6 5M4 16.5l1.6 1.6 3-3.1M12.5 7H20M12.5 17H20',
    shopping: 'M4 9h16l-1.5 9.2a2 2 0 0 1-2 1.8h-9a2 2 0 0 1-2-1.8zM8.5 9l2.2-5M15.5 9l-2.2-5M9.5 13v3.2M14.5 13v3.2',
    meals: 'M5 5.5h14a1.5 1.5 0 0 1 1.5 1.5v11.5A1.5 1.5 0 0 1 19 20H5a1.5 1.5 0 0 1-1.5-1.5V7A1.5 1.5 0 0 1 5 5.5M3.5 10h17M8 3.5v4M16 3.5v4',
    recipes: 'M12 6.6C10.3 5.2 7.6 4.7 4 4.9v13.2c3.6-.2 6.3.3 8 1.7 1.7-1.4 4.4-1.9 8-1.7V4.9c-3.6-.2-6.3.3-8 1.7m0 0v13.2',
    settings: 'M4 7h9M19 7h1M4 17h1M11 17h9M16 4.6a2.4 2.4 0 1 0 0 4.8 2.4 2.4 0 0 0 0-4.8M8 14.6a2.4 2.4 0 1 0 0 4.8 2.4 2.4 0 0 0 0-4.8',
    people: 'M9 5a3.4 3.4 0 1 0 0 6.8A3.4 3.4 0 0 0 9 5M2.8 19.5c.5-3.2 2.9-5 6.2-5s5.7 1.8 6.2 5M15.5 5.3a3.3 3.3 0 0 1 0 6.2M18 14.9c1.8.8 2.9 2.4 3.2 4.6',
    connections: 'M10.2 13.8a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1.4 1.4M13.8 10.2a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1.4-1.4',
    feedback: 'M5 5h14a1.5 1.5 0 0 1 1.5 1.5v9A1.5 1.5 0 0 1 19 17h-7l-4.5 3.5V17H5a1.5 1.5 0 0 1-1.5-1.5v-9A1.5 1.5 0 0 1 5 5M8 9.3h8M8 12.8h5',
    admin: 'M12 3.5l7.5 2.8v5.2c0 4.4-3 7.6-7.5 9-4.5-1.4-7.5-4.6-7.5-9V6.3zM8.8 12l2.3 2.3 4.2-4.4',
    light: 'M12 7.8a4.2 4.2 0 1 0 0 8.4 4.2 4.2 0 0 0 0-8.4M12 2.8v1.7M12 19.5v1.7M2.8 12h1.7M19.5 12h1.7M5.5 5.5l1.2 1.2M17.3 17.3l1.2 1.2M5.5 18.5l1.2-1.2M17.3 6.7l1.2-1.2',
    dark: 'M19.8 14.3A8.3 8.3 0 0 1 9.7 4.2a8.3 8.3 0 1 0 10.1 10.1',
    logout: 'M13.5 4H6a1.5 1.5 0 0 0-1.5 1.5v13A1.5 1.5 0 0 0 6 20h7.5M10 12h10.5M17 8.3l3.6 3.7-3.6 3.7',
    chevron: 'M9.5 5.5L16 12l-6.5 6.5',
    back: 'M14.5 5.5L8 12l6.5 6.5',
    edit: 'M4.5 19.5l.8-4L16 4.8a1.8 1.8 0 0 1 2.6 0l.6.6a1.8 1.8 0 0 1 0 2.6L8.5 18.7zM14 6.8l3.2 3.2',
    delete: 'M4.5 7h15M9 7V4.5h6V7M6.5 7l.8 12a1.3 1.3 0 0 0 1.3 1.2h6.8a1.3 1.3 0 0 0 1.3-1.2l.8-12M10.2 11v5.2M13.8 11v5.2',
    add: 'M12 5v14M5 12h14',
    minus: 'M5 12h14',
    check: 'M5 12.6l4.6 4.6L19.2 7',
    close: 'M6 6l12 12M18 6L6 18',
    search: 'M10.8 4.5a6.3 6.3 0 1 0 0 12.6 6.3 6.3 0 0 0 0-12.6M15.5 15.5l4.5 4.5',
    more: 'M5.5 12h.01M12 12h.01M18.5 12h.01',
    note: 'M5 4.5h14v10l-5 5H5zM19 14.5h-5v5M8.5 9h7M8.5 12.5h4',
    clock: 'M12 4a8 8 0 1 0 0 16 8 8 0 0 0 0-16M12 8v4.3l2.8 1.8',
    link: 'M13 5h6v6M19 5l-8 8M10 6.5H6A1.5 1.5 0 0 0 4.5 8v10A1.5 1.5 0 0 0 6 19.5h10a1.5 1.5 0 0 0 1.5-1.5v-4',
    heart: 'M12 19.5C6.5 16 4 13 4 9.7A4.2 4.2 0 0 1 8.2 5.5c1.7 0 3 .8 3.8 2.2.8-1.4 2.1-2.2 3.8-2.2A4.2 4.2 0 0 1 20 9.7c0 3.3-2.5 6.3-8 9.8',
    copy: 'M9 8.5h9.5a1 1 0 0 1 1 1V19a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V9.5a1 1 0 0 1 1-1M15.5 8.5V5a1 1 0 0 0-1-1H5.5a1 1 0 0 0-1 1v9a1 1 0 0 0 1 1H8',
    basket: 'M4 9h16l-1.5 9.2a2 2 0 0 1-2 1.8h-9a2 2 0 0 1-2-1.8zM8.5 9l2.2-5M15.5 9l-2.2-5',
    calendar: 'M5 5.5h14a1.5 1.5 0 0 1 1.5 1.5v11.5A1.5 1.5 0 0 1 19 20H5a1.5 1.5 0 0 1-1.5-1.5V7A1.5 1.5 0 0 1 5 5.5M3.5 10h17M8 3.5v4M16 3.5v4',
    filter: 'M4.5 7h15M7.5 12h9M10.5 17h3',
  };

  export function iconPath(name: IconName): string {
    return PATHS[name];
  }
</script>

<script lang="ts">
  interface Props {
    name: IconName;
    size?: number;
    /** Line weight in 24ths of the icon; heavier for small or emphasised icons. */
    weight?: number;
  }
  let { name, size = 22, weight = 1.9 }: Props = $props();
</script>

<svg
  class="sh-icon"
  width={size}
  height={size}
  viewBox="0 0 24 24"
  fill="none"
  stroke="currentColor"
  stroke-width={name === 'more' ? weight * 1.6 : weight}
  stroke-linecap="round"
  stroke-linejoin="round"
  aria-hidden="true"
  focusable="false"
>
  <path d={iconPath(name)} />
</svg>

<style>
  .sh-icon {
    display: block;
    flex-shrink: 0;
  }
</style>
