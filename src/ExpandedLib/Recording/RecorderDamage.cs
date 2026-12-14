#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace ExpandedLib.Recording;

/// <summary>The behaviour added to the recording player's entity: the game offers a mod damage only through
/// <see cref="EntityBehavior.OnEntityReceiveDamage"/>, which <c>Entity.ReceiveDamage</c> calls on each behaviour in
/// list order. This one is added last, so the health behaviour has already taken the damage off.</summary>
internal sealed class RecorderDamage(Entity entity, Action<JObject> taken)
  : EntityBehavior(entity)
{
  public override string PropertyName() => "exlibrecorderdamage";

  /// <summary>Hands <c>taken</c> the damage: <c>amount</c>, <c>type</c> (<c>EnumDamageType</c>), <c>source</c> and
  /// <c>healthAfter</c>, the health tree's <c>currenthealth</c> or absent without one. Healing and damage of nothing
  /// are left out.</summary>
  public override void OnEntityReceiveDamage(
    DamageSource damageSource,
    ref float damage
  )
  {
    if (damageSource.Type == EnumDamageType.Heal || damage <= 0)
      return;
    var fields = new JObject
    {
      ["amount"] = Math.Round(damage, 3),
      ["type"] = damageSource.Type.ToString(),
      ["source"] = Source(damageSource),
    };
    if (
      entity
        .WatchedAttributes.GetTreeAttribute("health")
        ?.TryGetFloat("currenthealth") is
      { } health
    )
      fields["healthAfter"] = Math.Round(health, 3);
    taken(fields);
  }

  private static JObject Source(DamageSource damageSource)
  {
    var source = new JObject { ["kind"] = damageSource.Source.ToString() };
    if (damageSource.SourceBlock?.Code is { } block)
    {
      source["block"] = block.ToString();
      if (damageSource.SourcePos is { } at)
        source["pos"] = new JArray(
          (int)Math.Floor(at.X),
          (int)Math.Floor(at.Y),
          (int)Math.Floor(at.Z)
        );
    }
    if (damageSource.GetCauseEntity()?.Code is { } code)
      source["entity"] = code.ToString();
    return source;
  }
}
#endif
