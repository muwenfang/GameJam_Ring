using System.Text;
using UnityEngine;
using Ring.Abilities;
using Ring.Flow;

var sb = new StringBuilder();
var flow = GameFlow.Instance;
var player = flow != null ? flow.Player : null;
if (player == null) return "player=null";
var caster = player.GetComponent<AbilityCaster>();
var runtime = player.Abilities;
sb.Append("state=").Append(flow.State).Append(" alive=").Append(!player.IsDead);
sb.Append(" actionLocked=").Append(caster.IsActionLocked)
  .Append(" casting=").Append(caster.IsCasting)
  .Append(" recovering=").Append(caster.IsRecovering)
  .Append(" visualActing=").Append(player.IsVisualActionActive());
foreach (var slot in new[] { AbilitySlot.Id, AbilitySlot.Ego, AbilitySlot.Superego })
{
    sb.Append("\n  ").Append(slot)
      .Append(" ready=").Append(runtime.IsReady(slot))
      .Append(" cd=").Append(runtime.GetCooldownRemaining(slot).ToString("0.00"))
      .Append("/").Append(runtime.GetCooldownSeconds(slot).ToString("0.00"));
}

return sb.ToString();
