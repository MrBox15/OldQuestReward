using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Utils;
using Path = System.IO.Path;

namespace OldQuestReward;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.mrbox15.oldquestreward";
    public string Name { get; init; } = "Old Quest Reward";
    public string Author { get; init; } = "MrBox15";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public bool HasPrepatcher { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad + 1)]
public class OldQuestRewardMod(
    ISptLogger<OldQuestRewardMod> logger,
    TemplateTable templateTable,
    JsonUtil jsonUtil) : IOnLoad
{
    private static readonly HashSet<MongoId> Money =
    [
        new("5449016a4bdc2d6f028b456f"), // roubles
        new("5696686a4bdc2da3298b456a"), // dollars
        new("569668774bdc2da2298b4568"), // euros
    ];

    private static bool IsItem(Reward reward) => reward.Type.ToString() == "Item";

    private static bool IsMoney(Reward reward) =>
        IsItem(reward) && reward.Items?.All(i => Money.Contains(i.Template)) == true;

    private static string Key(Reward reward) =>
        string.Join(",", (reward.Items ?? []).Select(i => i.Template.ToString()).Order());

    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        var json = await File.ReadAllTextAsync(Path.Combine(folder, "old_rewards.json"), cancellationToken);
        var oldRewards = jsonUtil.Deserialize<Dictionary<string, List<Reward>>>(json)!;

        var changed = 0;
        var skipped = 0;
        foreach (var (questId, items) in oldRewards)
        {
            if (!templateTable.Quests.TryGetValue(new MongoId(questId), out var quest) || quest.Rewards is null)
            {
                continue;
            }

            // Leave the quest alone if an old item no longer exists in the game
            if (items.Any(r => r.Items?.Any(i => !templateTable.Items.ContainsKey(i.Template)) == true))
            {
                skipped++;
                continue;
            }

            // Keep today's XP, reputation, unlocks and items, then add the old rewards
            var current = quest.Rewards.GetValueOrDefault("Success") ?? [];
            var oldCurrencies = items
                .Where(IsMoney)
                .SelectMany(r => r.Items!)
                .Select(i => i.Template)
                .ToHashSet();

            // Old money replaces today's money of the same currency only
            var kept = current
                .Where(r => !(IsMoney(r) && r.Items!.All(i => oldCurrencies.Contains(i.Template))))
                .ToList();

            // Do not add an item the quest already gives
            var have = kept.Where(IsItem).Select(Key).ToHashSet();
            quest.Rewards["Success"] = kept.Concat(items.Where(r => !have.Contains(Key(r)))).ToList();
            changed++;
        }

        logger.Success($"Old Quest Reward: restored rewards for {changed} quests, skipped {skipped}");
    }
}
