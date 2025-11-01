using System;
using System.Collections.Generic;
using System.Linq;
using Oxide.Core;
using Oxide.Core.Plugins;
using Oxide.Game.Rust.Cui;
using Newtonsoft.Json;

namespace Oxide.Plugins
{
    [Info("Clan Blueprint Sharing", "YourName", "1.0.0")]
    [Description("Automatically shares researched blueprints with clan members")]
    public class ClanBlueprintSharing : RustPlugin
    {
        private Configuration config;

        private class Configuration
        {
            [JsonProperty("Share on research (true/false)")]
            public bool ShareOnResearch { get; set; } = true;
            
            [JsonProperty("Notify clan members (true/false)")]
            public bool NotifyMembers { get; set; } = true;
            
            [JsonProperty("Notification duration (seconds)")]
            public float NotificationDuration { get; set; } = 5f;
            
            [JsonProperty("Log blueprint sharing (true/false)")]
            public bool EnableLogging { get; set; } = true;
        }

        protected override void LoadDefaultConfig()
        {
            Config.WriteObject(new Configuration(), true);
        }

        private void Init()
        {
            config = Config.ReadObject<Configuration>();
        }

        protected override void LoadDefaultMessages()
        {
            lang.RegisterMessages(new Dictionary<string, string>
            {
                ["BlueprintShared"] = "<color=green>{0}</color> researched <color=yellow>{1}</color> and it has been shared with your clan!",
                ["YouSharedBlueprint"] = "You researched <color=yellow>{0}</color> and shared it with your clan!",
                ["NoClan"] = "You are not in a clan - researched blueprints won't be shared."
            }, this);
        }

        private void OnItemResearch(ResearchTable table, Item item, BasePlayer player)
        {
            if (!config.ShareOnResearch) return;
            if (player == null) return;

            NextFrame(() =>
            {
                ShareBlueprintWithClan(player, item.info.shortname);
            });
        }

        private void OnItemCraftFinished(ItemCraftTask task, Item item)
        {
            if (!config.ShareOnResearch) return;
            if (item.info is BlueprintItem && task.blueprint != null)
            {
                var player = task.owner;
                if (player != null)
                {
                    NextFrame(() =>
                    {
                        ShareBlueprintWithClan(player, task.blueprint.targetItem.shortname);
                    });
                }
            }
        }

        private void ShareBlueprintWithClan(BasePlayer researcher, string itemShortname)
        {
            var clan = GetPlayerClan(researcher);
            if (clan == null) return;

            var itemDef = ItemManager.FindItemDefinition(itemShortname);
            if (itemDef == null) return;

            var blueprint = GetBlueprintForItem(itemDef);
            if (blueprint == null) return;

            var clanMembers = GetClanMembers(clan);
            if (clanMembers == null || clanMembers.Count == 0) return;

            int sharedCount = 0;
            foreach (var member in clanMembers)
            {
                if (member.UserIDString == researcher.UserIDString) continue;

                if (GiveBlueprintToPlayer(member, blueprint))
                {
                    sharedCount++;
                    
                    if (config.NotifyMembers)
                    {
                        NotifyPlayer(member, "BlueprintShared", researcher.displayName, itemDef.displayName.english);
                    }
                }
            }

            if (sharedCount > 0)
            {
                NotifyPlayer(researcher, "YouSharedBlueprint", itemDef.displayName.english);
                
                if (config.EnableLogging)
                {
                    Log($"{researcher.displayName} ({researcher.UserIDString}) researched {itemDef.displayName.english} and shared it with {sharedCount} clan members");
                }
            }
        }

        private bool GiveBlueprintToPlayer(BasePlayer player, ItemBlueprint bp)
        {
            if (player == null || bp == null) return false;

            if (player.blueprints.HasBlueprint(bp)) return false;

            player.blueprints.Add(bp);
            return true;
        }

        private object GetPlayerClan(BasePlayer player)
        {
            var clansPlugin = plugins.Find("Clans");
            if (clansPlugin != null)
            {
                return clansPlugin.Call("GetClanOf", player);
            }

            var friendsPlugin = plugins.Find("Friends");
            if (friendsPlugin != null)
            {
                return friendsPlugin.Call("GetClan", player.userID);
            }

            var rustIOClans = plugins.Find("RustIOClans");
            if (rustIOClans != null)
            {
                return rustIOClans.Call("GetClan", player.UserIDString);
            }

            if (player.currentTeam != 0UL)
            {
                return player.currentTeam;
            }

            return null;
        }

        private List<BasePlayer> GetClanMembers(object clan)
        {
            var members = new List<BasePlayer>();

            if (clan is ulong teamId)
            {
                RelationshipManager.PlayerTeam team;
                if (RelationshipManager.ServerInstance.teams.TryGetValue(teamId, out team))
                {
                    foreach (var memberId in team.members)
                    {
                        var member = BasePlayer.FindByID(memberId);
                        if (member != null && member.IsConnected)
                        {
                            members.Add(member);
                        }
                    }
                }
            }
            else
            {
                var clansPlugin = plugins.Find("Clans");
                if (clansPlugin != null)
                {
                    var memberIds = clansPlugin.Call("GetClanMembers", clan);
                    if (memberIds is List<string> stringIds)
                    {
                        foreach (var id in stringIds)
                        {
                            var member = BasePlayer.Find(id);
                            if (member != null && member.IsConnected)
                            {
                                members.Add(member);
                            }
                        }
                    }
                    else if (memberIds is List<ulong> ulongIds)
                    {
                        foreach (var id in ulongIds)
                        {
                            var member = BasePlayer.FindByID(id);
                            if (member != null && member.IsConnected)
                            {
                                members.Add(member);
                            }
                        }
                    }
                }
            }

            return members;
        }

        private ItemBlueprint GetBlueprintForItem(ItemDefinition itemDef)
        {
            foreach (var bp in ItemManager.bpList)
            {
                if (bp.targetItem == itemDef)
                {
                    return bp;
                }
            }
            return null;
        }

        private void NotifyPlayer(BasePlayer player, string messageKey, params object[] args)
        {
            var message = GetMessage(player, messageKey);
            if (args.Length > 0)
            {
                message = string.Format(message, args);
            }
            
            SendMessage(player, message);
        }

        private string GetMessage(BasePlayer player, string key)
        {
            return lang.GetMessage(key, this, player.UserIDString);
        }

        private void SendMessage(BasePlayer player, string message)
        {
            Player.Message(player, message, string.Empty, config.NotificationDuration);
        }

        [ChatCommand("clanblueprints")]
        private void ClanBlueprintsCommand(BasePlayer player, string command, string[] args)
        {
            var clan = GetPlayerClan(player);
            if (clan == null)
            {
                SendMessage(player, GetMessage(player, "NoClan"));
                return;
            }

            SendMessage(player, $"Clan blueprint sharing is enabled. Researched items will be automatically shared with clan members.");
        }

        private void Log(string message)
        {
            Puts($"[ClanBlueprintSharing] {message}");
        }
    }
}
