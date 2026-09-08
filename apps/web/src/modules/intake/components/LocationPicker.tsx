import { useId, useState } from "react";
import { useTranslation } from "react-i18next";

import { createLibraryLocation, type LibraryLocation } from "../../libraries";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { buildLocationOptions } from "../locations/locationHierarchy";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";

const controlClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";

export function LocationPicker({
  idPrefix,
  label,
  value,
  onChange,
  disabled = false,
  digital,
  locations,
  create,
}: Readonly<{
  idPrefix: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  digital: boolean;
  locations: LibraryLocationsState;
  create?: Readonly<{ client: LegivumApiClient; libraryId: string }>;
}>) {
  const { t } = useTranslation();
  const selectId = `${idPrefix}-location`;
  const options = buildLocationOptions(locations.locations);
  const controlDisabled = disabled || digital || locations.status !== "ready";

  return (
    <div>
      <label className="block text-sm font-semibold" htmlFor={selectId}>
        {label}
      </label>
      <select
        id={selectId}
        value={digital ? "" : value}
        disabled={controlDisabled}
        aria-describedby={digital ? `${selectId}-digital` : undefined}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className={controlClass}
      >
        <option value="">{t("copy.noLocation")}</option>
        {options.map((option) => (
          <option key={option.id} value={option.id}>
            {option.path}
          </option>
        ))}
      </select>
      {digital ? (
        <p
          id={`${selectId}-digital`}
          className="mt-2 text-xs leading-5 text-muted"
        >
          {t("intake.location.digital")}
        </p>
      ) : null}
      {locations.status === "loading" ? (
        <p role="status" className="mt-2 text-xs leading-5 text-muted">
          {t("intake.location.loading")}
        </p>
      ) : null}
      {locations.status === "ready" &&
      locations.locations.length === 0 &&
      !digital ? (
        <p className="mt-2 text-xs leading-5 text-muted">
          {t("intake.location.empty")}
        </p>
      ) : null}
      {locations.status === "unauthorized" ||
      locations.status === "unavailable" ||
      locations.status === "error" ? (
        <p
          role="alert"
          className="mt-2 text-xs font-semibold leading-5 text-ink"
        >
          {t(`intake.location.${locations.status}`)}
        </p>
      ) : null}
      {locations.isTruncated ? (
        <p role="status" className="mt-2 text-xs leading-5 text-muted">
          {t("intake.location.truncated")}
        </p>
      ) : null}
      {create !== undefined && !digital && locations.status === "ready" ? (
        <InlineLocationCreator
          client={create.client}
          libraryId={create.libraryId}
          onCreated={(location) => {
            locations.append(location);
            onChange(location.id);
          }}
        />
      ) : null}
    </div>
  );
}

function InlineLocationCreator({
  client,
  libraryId,
  onCreated,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  onCreated: (location: LibraryLocation) => void;
}>) {
  const { t } = useTranslation();
  const fieldId = useId();
  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const submit = async () => {
    const canonical = name.trim();
    if (canonical.length === 0 || Array.from(canonical).length > 120) {
      setMessage(t("copy.locationInvalid"));
      return;
    }
    setPending(true);
    setMessage(null);
    // Minimal in-place creation always adds a top-level location. Nested
    // placement stays in the dedicated location management screen.
    const outcome = await createLibraryLocation(client, libraryId, {
      name: canonical,
      parentLocationId: null,
      sortOrder: 0,
    });
    setPending(false);
    if (outcome.kind === "ok") {
      onCreated(outcome.location);
      setName("");
      setOpen(false);
      setMessage(null);
      return;
    }
    setMessage(t("copy.locationError"));
  };

  if (!open) {
    return (
      <button
        type="button"
        onClick={() => {
          setOpen(true);
        }}
        className="mt-2 min-h-11 text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
      >
        {t("copy.addLocation")}
      </button>
    );
  }

  return (
    <div className="mt-3 rounded-xl border border-line bg-canvas/60 p-3">
      <label
        className="block text-sm font-semibold"
        htmlFor={`${fieldId}-name`}
      >
        {t("copy.locationName")}
      </label>
      <input
        id={`${fieldId}-name`}
        value={name}
        disabled={pending}
        onChange={(event) => {
          setName(event.target.value);
        }}
        className={controlClass}
      />
      {message !== null ? (
        <p role="alert" className="mt-2 text-xs font-semibold text-ink">
          {message}
        </p>
      ) : null}
      <div className="mt-3 flex flex-wrap gap-3">
        <button
          type="button"
          disabled={pending}
          onClick={() => {
            void submit();
          }}
          className="min-h-11 rounded-full bg-brand px-4 text-sm font-semibold text-brand-contrast disabled:opacity-70"
        >
          {pending ? t("copy.creatingLocation") : t("copy.createLocation")}
        </button>
        <button
          type="button"
          disabled={pending}
          onClick={() => {
            setOpen(false);
            setMessage(null);
          }}
          className="min-h-11 rounded-full px-3 text-sm font-semibold text-muted underline-offset-4 hover:underline disabled:opacity-70"
        >
          {t("intake.location.createCancel")}
        </button>
      </div>
    </div>
  );
}
