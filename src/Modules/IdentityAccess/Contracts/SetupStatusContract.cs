namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record SetupStatusResponse(bool SetupRequired, bool AcceptsCode);
