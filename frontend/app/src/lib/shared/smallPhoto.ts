/**
 * The address of the small copy of a stored photo, for lists and thumbnails. The server makes it on first use and
 * sends the original when it cannot. Addresses on other sites (imported recipes) are returned unchanged.
 */
export function smallPhoto(path: string): string {
  return path.startsWith('/uploads/') && !path.includes('?') ? `${path}?size=small` : path;
}
