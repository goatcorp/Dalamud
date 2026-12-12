using System.Collections.Generic;
using System.Drawing;
using System.Linq;

using Dalamud.Configuration.Internal;

namespace Dalamud.Interface.Internal.Badge;

/// <summary>
/// Service responsible for managing user badges.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal class BadgeManager : IServiceType
{
    private readonly DalamudConfiguration configuration;

    private readonly List<BadgeInfo> badges =
    [
        new(() => "Test Badge",
            () => "Awarded for testing badges.",
            Artist: "goat",
            0,
            new Rectangle(189, 301, 526, 514),
            "937e8d5fbb48bd4949536cd65b8d35c426b80d2f830c5c308e2cdec422ae2244",
            BadgeUnlockMethod.User),

        new(() => "Fundraiser #1 Donor",
            () => "Awarded for participating in the first charity fundraiser.",
            Artist: "Berneri",
            1,
            new Rectangle(118, 235, 595, 587),
            "56e752257bd0cbb2944f95cc7b3cb3d0db15091dd043f7a195ed37028d079322",
            BadgeUnlockMethod.User),

        new(() => "Fundraiser #2 Donor",
            () => "Awarded for participating in the second charity fundraiser.",
            Artist: "Berneri",
            2,
            new Rectangle(194, 1, 650, 816),
            "88ef8f9aae7e6eeb9f52d2daf3d94612485e32b2accca5a4a6150fbe13785a3a",
            BadgeUnlockMethod.User),

        new(() => "Lv. 1 Plugin Developer",
            () => "Awarded for adding a dev plugin.",
            Artist: "Alligator",
            3,
            new Rectangle(2, 219, 807, 600),
            "f86e6970c592626b4490dee4795af3104e8bab42616e1b14662c060a2154935d", // badge_plugindev
            BadgeUnlockMethod.Internal),
    ];

    private readonly List<int> unlockedBadgeIndices = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="BadgeManager"/> class.
    /// </summary>
    /// <param name="configuration">Configuration to use.</param>
    [ServiceManager.ServiceConstructor]
    public BadgeManager(DalamudConfiguration configuration)
    {
        this.configuration = configuration;

        foreach (var usedBadge in this.configuration.UsedBadgePasswords)
        {
            this.TryUnlockBadge(usedBadge, BadgeUnlockMethod.Startup, out _);
        }
    }

    /// <summary>
    /// Gets the badges the user has unlocked.
    /// </summary>
    public IEnumerable<BadgeInfo> UnlockedBadges
        => this.badges.Where((_, index) => this.unlockedBadgeIndices.Contains(index));

    /// <summary>
    /// Unlock a badge with the given password and method.
    /// </summary>
    /// <param name="password">The password to unlock the badge with.</param>
    /// <param name="method">How we are unlocking this badge.</param>
    /// <param name="unlockedBadge">The badge that was unlocked, if the function returns true, null otherwise.</param>
    /// <returns>The unlocked badge, if one was unlocked by this call.</returns>
    public bool TryUnlockBadge(string password, BadgeUnlockMethod method, out BadgeInfo unlockedBadge)
    {
        var sha256 = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password));
        var hashString = Convert.ToHexString(sha256);

        foreach (var (idx, badge) in this.badges.Index().Where(x => x.Item.UnlockMethod == method || method == BadgeUnlockMethod.Startup))
        {
            if (!this.unlockedBadgeIndices.Contains(idx) && badge.UnlockSha256.Equals(hashString, StringComparison.OrdinalIgnoreCase))
            {
                if (method != BadgeUnlockMethod.Startup)
                {
                    this.configuration.UsedBadgePasswords.Add(password);
                    this.configuration.QueueSave();
                }

                this.unlockedBadgeIndices.Add(idx);
                unlockedBadge = badge;
                return true;
            }
        }

        unlockedBadge = null!;
        return false;
    }
}
