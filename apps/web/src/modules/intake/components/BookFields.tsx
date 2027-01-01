import type { Ref } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useHasServer } from "../../identity-access";
import { CopyFields } from "../../libraries";
import {
  compatibleMedium,
  mediumOptions,
  type IntakeReviewFields,
} from "../intakeDrafts";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { ContributorAutocomplete } from "./ContributorAutocomplete";
import { LocationPicker } from "./LocationPicker";

const inputClass = "input mt-1.5";

/** Everything that can be said about a book and the copy in hand. */
export function BookFields({
  client,
  idPrefix,
  fields,
  disabled,
  locations,
  locationWillClear = false,
  preferredMedium,
  titleRef,
  onChange,
}: Readonly<{
  client: LegivumApiClient;
  idPrefix: string;
  fields: IntakeReviewFields;
  disabled: boolean;
  locations: LibraryLocationsState;
  locationWillClear?: boolean;
  preferredMedium?: IntakeReviewFields["copyMedium"];
  titleRef?: Ref<HTMLInputElement>;
  onChange: (change: Partial<IntakeReviewFields>) => void;
}>) {
  const { t } = useTranslation();
  const hasServer = useHasServer();
  const options = mediumOptions(fields.format);
  return (
    <>
      <label
        className="mt-4 block text-sm font-semibold"
        htmlFor={`${idPrefix}-title`}
      >
        {t("books.add.titleLabel")}
      </label>
      <input
        id={`${idPrefix}-title`}
        ref={titleRef}
        value={fields.title}
        disabled={disabled}
        onChange={(event) => {
          onChange({ title: event.target.value });
        }}
        className={inputClass}
      />
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`${idPrefix}-subtitle`}
      >
        {t("books.add.subtitleLabel")}
      </label>
      <input
        id={`${idPrefix}-subtitle`}
        value={fields.subtitle}
        disabled={disabled}
        onChange={(event) => {
          onChange({ subtitle: event.target.value });
        }}
        className={inputClass}
      />
      <div className="mt-3">
        <ContributorAutocomplete
          client={client}
          id={`${idPrefix}-authors`}
          value={fields.authors}
          disabled={disabled}
          kind="authors"
          label={t("books.add.authorsLabel")}
          onChange={(value) => {
            onChange({ authors: value });
          }}
        />
      </div>
      <div className="mt-3">
        <ContributorAutocomplete
          client={client}
          id={`${idPrefix}-translators`}
          value={fields.translators}
          disabled={disabled}
          kind="translators"
          label={t("books.add.translatorsLabel")}
          onChange={(value) => {
            onChange({ translators: value });
          }}
        />
      </div>
      <label
        className="mt-3 block text-sm font-semibold"
        htmlFor={`${idPrefix}-isbn`}
      >
        {t("books.add.isbnLabel")}
      </label>
      <input
        id={`${idPrefix}-isbn`}
        value={fields.isbn}
        disabled={disabled}
        onChange={(event) => {
          onChange({ isbn: event.target.value });
        }}
        inputMode="numeric"
        className={inputClass}
      />
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <label className="field__label grid gap-1.5">
          {t("books.add.formatLabel")}
          <select
            value={fields.format}
            disabled={disabled}
            onChange={(event) => {
              const format = event.target.value as IntakeReviewFields["format"];
              onChange({
                format,
                copyMedium: compatibleMedium(
                  format,
                  preferredMedium ?? mediumOptions(format)[0],
                ),
              });
            }}
            className={inputClass}
          >
            <option value="Print">{t("books.formats.print")}</option>
            <option value="EBook">{t("books.formats.ebook")}</option>
            <option value="Audiobook">{t("books.formats.audiobook")}</option>
          </select>
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.mediumLabel")}
          <select
            value={fields.copyMedium}
            disabled={disabled || options.length === 1}
            onChange={(event) => {
              onChange({
                copyMedium: event.target
                  .value as IntakeReviewFields["copyMedium"],
              });
            }}
            className={inputClass}
          >
            {options.map((value) => (
              <option key={value} value={value}>
                {t(
                  value === "Digital"
                    ? "books.media.digital"
                    : "books.media.physical",
                )}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="mt-3">
        <LocationPicker
          idPrefix={idPrefix}
          label={t("copy.location")}
          value={fields.locationId ?? ""}
          disabled={disabled}
          digital={fields.copyMedium === "Digital"}
          locations={locations}
          onChange={(value) => {
            onChange({ locationId: value === "" ? null : value });
          }}
        />
        {fields.copyMedium === "Digital" && locationWillClear ? (
          <p role="status" className="mt-2 text-xs leading-5 text-ink">
            {t("intake.location.willClear")}
          </p>
        ) : null}
      </div>
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <ContributorAutocomplete
          client={client}
          id={`${idPrefix}-publisher`}
          value={fields.publisher}
          disabled={disabled}
          kind="publishers"
          label={t("books.add.publisherLabel")}
          onChange={(value) => {
            onChange({ publisher: value });
          }}
        />
        <label className="field__label grid gap-1.5">
          {t("books.add.placeLabel")}
          <input
            value={fields.publicationPlace}
            disabled={disabled}
            onChange={(event) => {
              onChange({ publicationPlace: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.yearLabel")}
          <input
            value={fields.publicationYear}
            disabled={disabled}
            inputMode="numeric"
            onChange={(event) => {
              onChange({ publicationYear: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.pagesLabel")}
          <input
            value={fields.pageCount}
            disabled={disabled}
            inputMode="numeric"
            onChange={(event) => {
              onChange({ pageCount: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.heightLabel")}
          <input
            value={fields.height}
            disabled={disabled}
            inputMode="decimal"
            onChange={(event) => {
              onChange({ height: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionNumberLabel")}
          <input
            value={fields.editionNumber}
            disabled={disabled}
            inputMode="numeric"
            onChange={(event) => {
              onChange({ editionNumber: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionStatementLabel")}
          <input
            value={fields.editionStatement}
            disabled={disabled}
            onChange={(event) => {
              onChange({ editionStatement: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.seriesLabel")}
          <input
            value={fields.seriesTitle}
            disabled={disabled}
            onChange={(event) => {
              onChange({ seriesTitle: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.seriesNumberLabel")}
          <input
            value={fields.seriesNumber}
            disabled={disabled}
            onChange={(event) => {
              onChange({ seriesNumber: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.titleLanguageLabel")}
          <input
            value={fields.titleLanguage}
            disabled={disabled}
            onChange={(event) => {
              onChange({ titleLanguage: event.target.value });
            }}
            className={inputClass}
          />
        </label>
        <label className="field__label grid gap-1.5">
          {t("books.add.editionLanguageLabel")}
          <input
            value={fields.editionLanguage}
            disabled={disabled}
            onChange={(event) => {
              onChange({ editionLanguage: event.target.value });
            }}
            className={inputClass}
          />
        </label>
      </div>
      <h3 className="t-h3 mt-6 mb-3">{t("copy.addDetails")}</h3>
      <div className="stack">
        <CopyFields
          idPrefix={idPrefix}
          fields={fields}
          format={fields.format}
          disabled={disabled}
          onChange={onChange}
        />
      </div>
      {hasServer ? (
        <label className="mt-4 flex min-h-11 items-center gap-3 text-sm font-semibold">
          <input
            type="checkbox"
            checked={fields.hideFromPublic}
            disabled={disabled}
            onChange={(event) => {
              onChange({ hideFromPublic: event.target.checked });
            }}
            className="size-4 accent-brand"
          />
          {t("intake.queue.private")}
        </label>
      ) : null}
    </>
  );
}
