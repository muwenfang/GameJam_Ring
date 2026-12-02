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
if (player == null) return "player=null";
var body = player.Body;
var caster = player.GetComponent<AbilityCaster>();
var input = Ring.Inputs.GameInput.Instance;
var runtime = player.Abilities;
var loadout = runtime.Loadout;
Vector2 pm = player.transform.position;
var t = typeof(Ring.Inputs.GameInput);

var slots = new[] { AbilitySlot.Id, AbilitySlot.Ego, AbilitySlot.Superego };
foreach (var slot in slots)
{
    AbilityCard card;
    bool has = loadout.TryGet(slot, out card);
    sb.Append("\n slot ").Append(slot).Append(" has=").Append(has);
    if (!has) continue;

    sb.Append(" card=").Append(card.ToDisplayName());

    bool ready = false;
    for (int i = 0; i < 250; i++)
    {
        Thread.Sleep(100);
        if (!caster.IsActionLocked && !player.IsVisualActionActive() && runtime.IsReady(slot))
        {
            ready = true;
            break;
        }
    }

    // 角色保持朝右；把鼠标注入到左侧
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
    Thread.Sleep(250);
    CombatEvents.OnSkillCast -= handler;

    sb.Append(" ready=").Append(ready).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(beforeSign)
      .Append(" after=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
      .Append(" aimInjected=").Append(input.HasValidAim)
      .Append(" eventAim=").Append(gotEvent ? eventAim.ToString() : "none");
}

return sb.ToString();
