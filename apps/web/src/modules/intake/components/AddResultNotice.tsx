import { useTranslation } from "react-i18next";

export type AddResult = Readonly<{
  title: string;
  kind: "added" | "added-without-cover" | "queued" | "failed";
}>;

export function AddResultNotice({ result }: Readonly<{ result: AddResult }>) {
  const { t } = useTranslation();
  const tone =
    result.kind === "failed"
      ? "error"
      : result.kind === "added"
        ? "success"
        : "warn";
  return (
    <p
      role={result.kind === "failed" ? "alert" : "status"}
      className={`notice notice--${tone}`}
    >
      <span>
        {t(`intake.find.result.${result.kind}`, { title: result.title })}
      </span>
    </p>
  );
}
