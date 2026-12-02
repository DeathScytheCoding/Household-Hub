public static class HouseholdAuthorization
{
    public static bool IsAuthenticated(AuthSession? session) => session is not null;
    public static bool CanManageHousehold(AuthSession? session) => session?.Role == "administrator";
    public static bool CanReadPersonalResource(AuthSession? session, Guid ownerId, bool isShared) =>
        session is not null && (isShared || session.UserId == ownerId);
}
