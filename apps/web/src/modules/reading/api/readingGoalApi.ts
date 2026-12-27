import type { LegivumApiClient } from "../../../shared/api/apiClient";

export type YearlyGoal = Readonly<{
  year: number;
  /** Null when the reader set no goal for this year. */
  targetBooks: number | null;
  finishedBooks: number;
  revision: number | string | null;
}>;

export type GoalChangeOutcome = "ok" | "conflict" | "invalid" | "error";

const csrf = { "X-CSRF-Token": "managed-by-auth-provider" } as const;

export async function getYearlyGoal(
  client: LegivumApiClient,
  year: number,
): Promise<YearlyGoal | null> {
  try {
    const { data } = await client.GET("/api/v1/reading-goals/{year}", {
      params: { path: { year } },
    });
    return data === undefined
      ? null
      : {
          year,
          targetBooks:
            data.targetBooks === null ? null : Number(data.targetBooks),
          finishedBooks: Number(data.finishedBooks),
          revision: data.revision,
        };
  } catch {
    return null;
  }
}

export async function setYearlyGoal(
  client: LegivumApiClient,
  goal: YearlyGoal,
  targetBooks: number,
): Promise<GoalChangeOutcome> {
  try {
    const { response } = await client.PUT("/api/v1/reading-goals/{year}", {
      body: { targetBooks, expectedRevision: goal.revision },
      params: { path: { year: goal.year }, header: csrf },
    });
    return outcomeOf(response);
  } catch {
    return "error";
  }
}

export async function removeYearlyGoal(
  client: LegivumApiClient,
  goal: YearlyGoal,
): Promise<GoalChangeOutcome> {
  if (goal.revision === null) return "ok";
  try {
    const { response } = await client.DELETE("/api/v1/reading-goals/{year}", {
      params: {
        path: { year: goal.year },
        query: { expectedRevision: goal.revision },
        header: csrf,
      },
    });
    return outcomeOf(response);
  } catch {
    return "error";
  }
}

function outcomeOf(response: Response): GoalChangeOutcome {
  if (response.ok) return "ok";
  if (response.status === 409) return "conflict";
  return response.status === 400 ? "invalid" : "error";
}
