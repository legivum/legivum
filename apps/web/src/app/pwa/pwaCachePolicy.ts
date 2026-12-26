export const PWA_NAVIGATION_FALLBACK_DENYLIST = [
  /^\/api(?:\/|$)/i,
  /^\/connect(?:\/|$)/i,
  /^\/auth(?:\/|$)/i,
  /^\/login(?:\/|$)/i,
  /^\/setup(?:\/|$)/i,
  /^\/join(?:\/|$)/i,
  /^\/health(?:\/|$)/i,
  /^\/openapi(?:\/|$)/i,
  /^\/mcp(?:\/|$)/i,
] as const;
