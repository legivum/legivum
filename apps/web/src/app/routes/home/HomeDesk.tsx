import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import { HomeRoute, useAuth } from "../../../modules/identity-access";
import { LibraryShortcuts } from "../../../modules/libraries";
import { BackupReminder } from "../../../modules/phone";
import { ContinueReading, ReadingGoals } from "../../../modules/reading";

export function AppHome() {
  return <HomeRoute authenticated={<HomeDesk />} />;
}

// The signed-in home: what the reader is in the middle of, and the way into
// each library.
function HomeDesk() {
  const { t } = useTranslation();
  const { account, apiClient, mode } = useAuth();
  return (
    <section className="page page--medium">
      <header className="page-head">
        <h1 className="t-title">
          {mode === "local"
            ? t("home.greetingAlone")
            : t("home.greeting", { username: account?.username ?? "" })}
        </h1>
      </header>

      <BackupReminder />

      <section className="section mt-2" aria-labelledby="continue-title">
        <div className="section__head">
          <h2 id="continue-title" className="t-h2">
            {t("home.continueTitle")}
          </h2>
          <Link to="/reading" className="link t-small">
            {t("home.allReading")}
          </Link>
        </div>
        <ContinueReading client={apiClient} />
      </section>

      {mode === "local" ? null : <ReadingGoals client={apiClient} />}

      <section className="section" aria-labelledby="libraries-title">
        <div className="section__head">
          <h2 id="libraries-title" className="t-h2">
            {t("home.librariesTitle")}
          </h2>
          <Link to="/libraries" className="link t-small">
            {t("home.allLibraries")}
          </Link>
        </div>
        <LibraryShortcuts client={apiClient} />
      </section>
    </section>
  );
}
