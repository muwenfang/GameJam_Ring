using System;
using System.Text;
using System.Threading;
using UnityEngine;
using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;

var sb = new StringBuilder();
var flow = GameFlow.Instance;
var player = flow != null ? flow.Player : null;
if (player == null) return "player=null state=" + (flow != null ? flow.State.ToString() : "null");

var body = player.Body;
var caster = player.GetComponent<AbilityCaster>();
var input = Ring.Inputs.GameInput.Instance;
var runtime = player.Abilities;
Vector2 pm = player.transform.position;
var t = typeof(Ring.Inputs.GameInput);

sb.Append("state=").Append(flow.State).Append(" player=").Append(player.name)
  .Append(" facing=").Append(body.FacingVector).Append("/").Append(body.FacingSign);

bool WaitIdle(AbilitySlot slot, int maxMs)
{
    for (int i = 0; i < maxMs / 100; i++)
    {
        if (!caster.IsActionLocked && !player.IsVisualActionActive() && runtime.IsReady(slot))
        {
            return true;
        }

        Thread.Sleep(100);
    }

    return false;
}

foreach (var slot in new[] { AbilitySlot.Superego, AbilitySlot.Id })
{
    AbilityCard card;
    if (!runtime.Loadout.TryGet(slot, out card))
    {
        sb.Append("\n  ").Append(slot).Append(" 无卡");
        continue;
    }

    bool ready = WaitIdle(slot, 20000);
    if (!ready)
    {
        sb.Append("\n  ").Append(slot).Append(" 20s 未就绪 locked=").Append(caster.IsActionLocked)
          .Append(" acting=").Append(player.IsVisualActionActive());
        continue;
    }

    t.GetField("aimWorldPoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        .SetValue(input, new Vector2(pm.x - 3f, pm.y + 0.3f));
    t.GetField("aimValid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        .SetValue(input, true);

    Vec2 before = body.FacingVector;
    int beforeSign = body.FacingSign;
    bool gotEvent = false;
    Vec2 eventAim = default;
    Action<SkillCastEvent> handler = e =>
    {
        if (e.CasterId == player.Id && e.Slot == slot)
        {
            eventAim = e.AimPoint;
            gotEvent = true;
        }
    };

    CombatEvents.OnSkillCast += handler;
    bool ok = caster.Cast(slot);
    Thread.Sleep(300);
    CombatEvents.OnSkillCast -= handler;

    sb.Append("\n  ").Append(slot).Append(" card=").Append(card.ToDisplayName()).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(beforeSign)
      .Append(" after=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
      .Append(" aimInjected=").Append(input.HasValidAim)
      .Append(" eventAim=").Append(gotEvent ? eventAim.ToString() : "none");
}

return sb.ToString();
