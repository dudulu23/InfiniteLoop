using System.Text;
using AscNet.Common.Mods;

namespace AscNet.GameServer.Commands
{
    [CommandName("mod")]
    internal class ModCommand : Command
    {
        public ModCommand(Session session, string[] args, bool validate = true) : base(session, args, validate) { }

        public override string Help => "List, switch or reload data mods from ServerMods/ (server-side; Mods/ is the client side).";

        [Argument(0, @"^(list|on|off|reload)$", "list | on | off | reload", ArgumentFlags.Optional | ArgumentFlags.IgnoreCase)]
        string Action { get; set; } = "list";

        [Argument(1, @"^[^\s]+$", "Mod id (the directory name)", ArgumentFlags.Optional | ArgumentFlags.IgnoreCase)]
        string Id { get; set; } = string.Empty;

        public override void Execute()
        {
            switch (Action.ToLowerInvariant())
            {
                case "reload":
                    ServerMods.Reload();
                    throw new CommandMessageCallbackException(
                        BuildList("Server mods reloaded") +
                        "\nTable data is live now; modules that snapshot tables at startup (draw groups, shop catalogs) pick it up on the next server start.");

                case "on":
                case "off":
                    if (Id.Length == 0)
                        throw new CommandMessageCallbackException($"/mod {Action} <id> — id is required; see /mod list.");
                    ServerMod? mod = ServerMods.SetEnabled(Id, Action.Equals("on", StringComparison.OrdinalIgnoreCase));
                    if (mod is null)
                        throw new CommandMessageCallbackException($"No mod with id '{Id}' under {ServerMods.RootDirectory}.");
                    throw new CommandMessageCallbackException(
                        $"/mod {Action} {mod.Id}: {(mod.Enabled ? "on" : "off")} ({mod.Summary()})\n" + BuildList("Server mods"));

                default:
                    ServerMods.EnsureLoaded();
                    throw new CommandMessageCallbackException(BuildList("Server mods"));
            }
        }

        private static string BuildList(string title)
        {
            StringBuilder builder = new(title);
            builder.Append(" (").Append(ServerMods.RootDirectory).AppendLine("):");
            IReadOnlyList<ServerMod> mods = ServerMods.All;
            if (mods.Count == 0)
            {
                builder.AppendLine("No mods installed. Create ServerMods/<id>/mod.json to add one.");
                return builder.ToString().TrimEnd();
            }

            foreach (ServerMod mod in mods)
            {
                string state = !mod.Loaded ? "invalid" : mod.Enabled ? "on" : "off";
                builder.Append($"[{state}] {mod.Id}");
                if (mod.Name.Length > 0 && !string.Equals(mod.Name, mod.Id, StringComparison.Ordinal))
                    builder.Append(" — ").Append(mod.Name);
                builder.Append(": ").AppendLine(mod.Summary());
            }
            return builder.ToString().TrimEnd();
        }
    }
}
