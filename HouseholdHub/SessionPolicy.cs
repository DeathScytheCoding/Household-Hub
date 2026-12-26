// How long a sign-in lasts.

/// <summary>
/// A sign-in ends after a time without use, and after a longest time however much it is used. Both are far longer on a
/// device where the member asked to stay signed in.
/// </summary>
public static class SessionPolicy
{
    /// <summary>The longest a sign-in lasts on a device that was not asked to remember it.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    /// <summary>How long such a sign-in may go unused.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    /// <summary>The longest a remembered sign-in lasts.</summary>
    public static readonly TimeSpan RememberedLifetime = TimeSpan.FromDays(365);

    /// <summary>How long a remembered sign-in may go unused.</summary>
    public static readonly TimeSpan RememberedIdle = TimeSpan.FromDays(90);

    /// <summary>The longest a sign-in lasts.</summary>
    /// <param name="remembered">Whether the member asked to stay signed in.</param>
    /// <returns>The time from signing in until the sign-in ends.</returns>
    public static TimeSpan LifetimeFor(bool remembered) => remembered ? RememberedLifetime : Lifetime;
}
