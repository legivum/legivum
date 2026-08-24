const invitationCredentialPattern = /^v1\.[A-Za-z0-9_-]{43}$/u;

interface JoinLocation {
  readonly hash: string;
  readonly pathname: string;
  readonly search: string;
}

interface JoinHistory {
  readonly state: unknown;
  replaceState(data: unknown, unused: string, url?: string | URL | null): void;
}

export function readAndClearJoinCredential(
  location: JoinLocation = window.location,
  history: JoinHistory = window.history,
): string | null {
  const credential = location.hash.slice(1);
  if (location.hash.length > 0) {
    history.replaceState(
      history.state,
      "",
      `${location.pathname}${location.search}`,
    );
  }
  return invitationCredentialPattern.test(credential) ? credential : null;
}
