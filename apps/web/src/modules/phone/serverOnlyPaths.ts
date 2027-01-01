/** Pages about what only a server can do. Without one they lead to the page that explains it. */
const SERVER_ONLY =
  /^\/(?:libraries\/[^/]+\/(?:import|invitations|categories|authors|publishers)|reading\/notes|export|assistants(?:\/connect)?|join)\/?$/u;

export const serverOnlyPaths = (path: string) => SERVER_ONLY.test(path);
