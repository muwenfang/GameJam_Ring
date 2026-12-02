using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using UnityEngine;
using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;

var sb = new StringBuilder();
var flow = GameFlow.Instance;
if (flow == null) return "flow=null (域重载)";

// 确保处于比赛内（Collect），且玩家已生成
for (int i = 0; i < 100 && (flow.State != MatchState.Collect || flow.Player == null); i++)
{
    if (flow.State == MatchState.Victory || flow.State == MatchState.Elimination || flow.State == MatchState.MainMenu)
    {
        flow.ReturnToMenu();
        Thread.Sleep(500);
        flow.StartMatch();
    }

    Thread.Sleep(150);
}

var player = flow.Player;
if (player == null) return "player=null state=" + flow.State;

var body = player.Body;
var caster = player.GetComponent<AbilityCaster>();
var input = Ring.Inputs.GameInput.Instance;
var runtime = player.Abilities;
Vector2 pm = player.transform.position;
var t = typeof(Ring.Inputs.GameInput);

sb.Append("state=").Append(flow.State).Append(" player=").Append(player.name)
  .Append(" facing=").Append(body.FacingVector).Append("/").Append(body.FacingSign);

var done = new HashSet<AbilitySlot>();
var order = new[] { AbilitySlot.Ego, AbilitySlot.Superego, AbilitySlot.Id };
foreach (var slot in order)
{
    if (done.Contains(slot)) continue;
    AbilityCard card;
    if (!runtime.Loadout.TryGet(slot, out card))
    {
        sb.Append("\n  ").Append(slot).Append(" 无卡");
        continue;
    }

    bool ready = false;
    for (int i = 0; i < 80; i++)
    {
        if (!caster.IsActionLocked && !player.IsVisualActionActive() && runtime.IsReady(slot))
        {
            ready = true;
            break;
        }

        Thread.Sleep(100);
    }

    if (!ready)
    {
        sb.Append("\n  ").Append(slot).Append(" 未就绪 actionLocked=").Append(caster.IsActionLocked)
          .Append(" visualActing=").Append(player.IsVisualActionActive())
          .Append(" ready=").Append(runtime.IsReady(slot));
        continue;
    }

    // 角色朝右，鼠标注入到左侧（旧版会因此朝左）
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
    done.Add(slot);

    sb.Append("\n  ").Append(slot).Append(" card=").Append(card.ToDisplayName()).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(beforeSign)
      .Append(" after=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
      .Append(" aimInjected=").Append(input.HasValidAim)
      .Append(" eventAim=").Append(gotEvent ? eventAim.ToString() : "none");
}

return sb.ToString();
