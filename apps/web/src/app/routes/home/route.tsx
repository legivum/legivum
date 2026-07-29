import { useTranslation } from "react-i18next";

export function Component() {
  const { t } = useTranslation();

  return (
    <section className="mx-auto grid min-h-[calc(100dvh-5rem)] w-full max-w-7xl items-center gap-14 px-5 py-16 sm:px-8 sm:py-20 lg:grid-cols-[minmax(0,1.05fr)_minmax(20rem,0.95fr)] lg:px-12 lg:py-24">
      <div className="max-w-3xl">
        <p className="mb-5 text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("home.eyebrow")}
        </p>
        <h1 className="text-balance font-display text-[clamp(3rem,10vw,6.8rem)] font-semibold leading-[0.93] tracking-[-0.055em] text-ink">
          {t("home.titleLead")}
          <span className="block text-brand">{t("home.titleAccent")}</span>
        </h1>
        <p className="mt-7 max-w-2xl text-pretty text-lg leading-8 text-muted sm:text-xl">
          {t("home.description")}
        </p>

        <ul className="mt-9 flex flex-wrap gap-x-6 gap-y-3 text-sm font-medium text-muted">
          {(["private", "selfHosted", "openSource"] as const).map((item) => (
            <li className="inline-flex items-center gap-2" key={item}>
              <span className="size-1.5 rounded-full bg-accent" aria-hidden />
              {t(`home.traits.${item}`)}
            </li>
          ))}
        </ul>
      </div>

      <div
        className="relative mx-auto h-[25rem] w-full max-w-md sm:h-[31rem]"
        aria-hidden
      >
        <div className="absolute inset-x-[8%] bottom-[5%] top-[18%] rotate-[-6deg] rounded-[2rem] border border-line bg-paper shadow-book" />
        <div className="absolute inset-x-[4%] bottom-[9%] top-[10%] rotate-[4deg] rounded-[2rem] border border-line bg-paper-warm shadow-book" />
        <div className="absolute inset-x-[10%] bottom-[3%] top-[4%] overflow-hidden rounded-[2rem] border border-line bg-paper shadow-book">
          <div className="absolute inset-y-0 left-0 w-3 bg-brand" />
          <div className="flex h-full flex-col justify-between p-9 pl-12 sm:p-12 sm:pl-16">
            <div>
              <span className="block h-px w-14 bg-accent" />
              <p className="mt-6 font-display text-4xl font-semibold leading-tight text-ink sm:text-5xl">
                {t("home.bookTitle")}
              </p>
            </div>
            <div className="space-y-3">
              <span className="block h-1.5 w-full rounded-full bg-line" />
              <span className="block h-1.5 w-4/5 rounded-full bg-line" />
              <span className="block h-1.5 w-2/3 rounded-full bg-line" />
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
