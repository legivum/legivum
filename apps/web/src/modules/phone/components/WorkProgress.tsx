/** How far something has come that may take a while with many photos. */
export function WorkProgress({
  label,
  done,
  all,
}: Readonly<{ label: string; done: number; all: number }>) {
  const percent = all === 0 ? 100 : Math.round((done / all) * 100);
  return (
    <div className="mt-3">
      <p role="status" className="status-text m-0 mb-2">
        {label}
      </p>
      <div
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={percent}
        className="progress"
      >
        <span style={{ width: `${percent.toString()}%` }} />
      </div>
    </div>
  );
}
