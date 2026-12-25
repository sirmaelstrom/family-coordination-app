<script module lang="ts">
  /** The card colour a dish has when it has no photo (app.css). */
  export const toneOf = (seed: number, plain = false): string => (plain ? 'tone-plain' : `tone-${seed % 4}`);
</script>

<script lang="ts">
  import { smallPhoto } from '#lib/shared/smallPhoto.ts';
  import { cropTo, isRead, profileOf, type Profile } from './focal.ts';
  import { fitName, padOf, typeset } from './type.ts';

  // A dish as a picture. With a photo, the photo, cropped to where the food is. Without one, the dish is set the
  // way a menu sells it: its name large, then what is in it. Either way it fills the same frame with the same weight.
  // How brightly it is lit comes from around it (--light): see tokens.css.

  interface Props {
    name: string;
    imagePath: string | null;
    /** Picks the menu card's colour, so a dish keeps the same one everywhere. */
    seed: number;
    contents?: string[];
    /** A small square: no room for a name, so the menu card shows a bowl. A letter would be read as the day's. */
    thumb?: boolean;
    /** One of many in a list or picker: the small copy of the photo is enough. A thumb always gets it. */
    tile?: boolean;
    /** Something with no recipe, such as leftovers: set quieter. */
    plain?: boolean;
    flying?: boolean;
    /** Buttons stand over the top edge: start the name under them. */
    crowned?: boolean;
    /** Space around the words, in px, when they line up with something outside. */
    inset?: number;
    /** The name's largest size, in px, where names stand side by side. */
    largest?: number;
    /** Kept free to the right of the name, in px, for a button that stands there. */
    beside?: number;
    /** Far down a long list: fetch the photo when it nears the screen. */
    lazy?: boolean;
  }

  let { name, imagePath, seed, contents = [], thumb = false, tile = false, plain = false, flying = false, crowned = false, inset, largest = Infinity, beside = 0, lazy = false }: Props = $props();

  let width = $state(0);
  let height = $state(0);
  let profile = $state<Profile | null>(null);
  let broken = $state(false);
  const full = $derived(!thumb && !tile);
  const photo = $derived(imagePath && !broken ? (full ? imagePath : smallPhoto(imagePath)) : null);
  /** Opened from a list, the copy shown there stands in until the full photo is here. */
  let arrived = $state<string | null>(null);
  const standIn = $derived.by(() => {
    if (!photo || !full || arrived === photo) return null;
    const copy = smallPhoto(photo);
    return copy !== photo && isRead(copy) ? copy : null;
  });
  const position = $derived(cropTo(profile, height ? width / height : 0));

  function onload(e: Event): void {
    profile = profileOf(e.currentTarget as HTMLImageElement);
  }

  const pad = $derived(inset ?? padOf(width));
  /** A tall column has the height to give each ingredient its own line. */
  const column = $derived(contents.length > 2 && width >= 150 && width < 260 && height > width * 1.7);
  const sentence = $derived(
    !column && height > 180 ? contents.slice(0, 9).join(', ') : '',
  );
  const small = $derived(Math.min(17, Math.max(15, width * 0.046)));
  const nameSize = $derived(Math.min(largest, fitName(name, width - beside, (crowned ? height - 56 : height) * (sentence ? 0.62 : column ? 0.4 : 1), pad)));
  /** Whole lines only: what doesn't fit under the name is left out, not cut through. */
  let nameHeight = $state(0);
  const room = $derived(height - nameHeight - 12 - pad);
  const lines = $derived(Math.max(0, Math.floor(room / (small * (column ? 1.6 : 1.4)))));
  /** A short list spreads out to use the column, up to two lines' worth each. */
  const leading = $derived(Math.min(small * 2.1, Math.max(small * 1.6, room / Math.min(contents.length, lines || 1))));
</script>

<span
  class="dish {toneOf(seed, plain)}"
  class:thumb
  class:crowned
  class:photo={photo}
  style:--pad="{pad}px"
  style:--beside="{beside}px"
  style:view-transition-name={flying ? 'dish' : undefined}
  bind:clientWidth={width}
  bind:clientHeight={height}
>
  {#if photo}
    {#if standIn}<img class="stand-in" src={standIn} alt="" draggable="false" decoding="sync" style:object-position={position} {onload} />{/if}
    <img
      src={photo}
      alt=""
      draggable="false"
      loading={lazy ? 'lazy' : 'eager'}
      decoding={lazy ? 'async' : 'sync'}
      style:object-position={position}
      onload={(e) => {
        onload(e);
        arrived = photo;
      }}
      onerror={() => (broken = true)}
    />
  {:else if thumb}
    <svg class="bowl" viewBox="0 0 24 24" aria-hidden="true"><path d="M3.500 12h17c0 4.300-2.700 7.500-6.500 7.500h-4c-3.800 0-6.500-3.200-6.500-7.500Z" /><path class="steam" d="M9 9.200c-1.100-1.500 1.100-2.500 0-4.200M14.500 9.200c-1.100-1.500 1.100-2.500 0-4.200" /></svg>
  {:else}
    <span class="name" style:font-size="{nameSize}px" bind:clientHeight={nameHeight}>{typeset(name, (width - pad * 2 - beside) / nameSize)}</span>
    {#if column}
      <span class="column" style:font-size="{small}px" style:line-height="{leading}px">
        {#each contents.slice(0, lines) as item, i (i)}<span>{item}</span>{/each}
      </span>
    {:else if sentence && lines > 0}
      <span class="contents" style:font-size="{small}px"><span style:-webkit-line-clamp={lines} style:line-clamp={lines}>{sentence}</span></span>
    {/if}
  {/if}
</span>

<style>
  .dish {
    position: relative;
    container-type: size;
    display: flex;
    flex-direction: column;
    gap: 12px;
    width: 100%;
    height: 100%;
    overflow: hidden;
    background: var(--card);
    color: var(--card-text);
    text-align: left;
  }
  .photo {
    background: var(--recess);
  }
  img {
    width: 100%;
    height: 100%;
    object-fit: cover;
    display: block;
    filter: var(--light, none);
    transition: filter var(--glide);
  }
  .stand-in,
  .stand-in + img {
    position: absolute;
    inset: 0;
  }
  .name {
    padding: var(--pad) calc(var(--pad) + var(--beside)) 0 var(--pad);
    font: 650 1rem/1.06 var(--dish);
    letter-spacing: -0.015em;
    text-wrap: pretty;
    overflow-wrap: break-word;
  }
  .crowned .name {
    padding-top: 72px;
  }
  .contents {
    margin-top: auto;
    padding: 0 var(--pad) var(--pad);
    font: 500 1rem/1.4 var(--ui);
    text-wrap: pretty;
  }
  .contents span {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
  .column {
    display: grid;
    padding: 0 var(--pad);
    font-family: var(--ui);
    font-weight: 500;
  }
  .column span {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .bowl {
    width: min(62%, 40px);
    margin: auto;
    fill: currentColor;
    opacity: 0.8;
  }
  .steam {
    fill: none;
    stroke: currentColor;
    stroke-width: 1.7;
    stroke-linecap: round;
  }
</style>
