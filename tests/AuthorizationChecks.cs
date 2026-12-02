var ownerId = Guid.NewGuid();
var strangerId = Guid.NewGuid();
var administrator = new AuthSession("a", "a", "a", "admin@example.test", "administrator", ownerId);
var standardUser = new AuthSession("b", "b", "b", "user@example.test", "standard", strangerId);

Require(HouseholdAuthorization.CanManageHousehold(administrator), "administrator can manage household");
Require(!HouseholdAuthorization.CanManageHousehold(standardUser), "standard user cannot manage household");
Require(!HouseholdAuthorization.CanManageHousehold(null), "anonymous user cannot manage household");
Require(HouseholdAuthorization.CanReadPersonalResource(standardUser, strangerId, false), "owner can read personal resource");
Require(!HouseholdAuthorization.CanReadPersonalResource(standardUser, ownerId, false), "different user cannot read private resource");
Require(HouseholdAuthorization.CanReadPersonalResource(standardUser, ownerId, true), "authenticated user can read shared resource");
Require(!HouseholdAuthorization.CanReadPersonalResource(null, ownerId, true), "anonymous user cannot read shared resource");
Console.WriteLine("PASS: administrator, standard-user, ownership, shared-resource, and anonymous authorization checks.");

static void Require(bool condition, string check)
{
    if (!condition) throw new InvalidOperationException($"Authorization check failed: {check}.");
}
