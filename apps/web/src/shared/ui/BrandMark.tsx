import { brandBody, brandBox, brandSpine } from "./brandPaths";

// The Legivum turtle. It is decorative: the link or heading beside it carries
// the name.
export function BrandMark({ className }: Readonly<{ className?: string }>) {
  return (
    <svg
      aria-hidden
      focusable="false"
      viewBox={`${String(brandBox.x)} ${String(brandBox.y)} ${String(brandBox.width)} ${String(brandBox.height)}`}
      fill="currentColor"
      className={className}
    >
      <path fillRule="evenodd" d={brandBody} />
      <path opacity={0.62} d={brandSpine} />
    </svg>
  );
}
