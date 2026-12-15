#if GAME_GE_1_22
using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ExpandedLib.DevTools;

/// <summary>The command root every dev tool hangs its sub-command on: <c>/exmod</c> on a server, <c>.exmod</c> on a
/// client. The root's description and help belong to its host; a tool adds only its sub-command.</summary>
internal static class DevToolsCommands
{
  /// <summary>The root command's name, without the slash or dot.</summary>
  internal const string Root = "exmod";

  /// <summary>Gets or creates the root on <paramref name="api"/>'s side, gives it the chat privilege the root
  /// carries, and hands it to <paramref name="build"/>, which adds one sub-command with BeginSubCommand ...
  /// EndSubCommand. Order-free against the host: both go through GetOrCreate. Main thread, from a mod system's
  /// StartServerSide or StartClientSide.</summary>
  /// <param name="api">The side's API: a server or a client API.</param>
  /// <param name="build">Adds the tool's sub-command to the root it is given.</param>
  /// <exception cref="ArgumentNullException">api or build is null.</exception>
  internal static void Attach(ICoreAPI api, Action<IChatCommand> build)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(build);
    IChatCommand root = api
      .ChatCommands.GetOrCreate(Root)
      .RequiresPrivilege(Privilege.chat);
    build(root);
  }
}
#endif
