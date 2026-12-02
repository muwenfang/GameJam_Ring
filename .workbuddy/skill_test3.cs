using System;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using Ring.Combat;
using Ring.Flow;

var sb = new StringBuilder();
var flow = GameFlow.Instance;
var player = flow != null ? flow.Player : null;
if (player == null) return "player=null";
var body = player.Body;
var caster = player.GetComponent<AbilityCaster>();
var input = Ring.Inputs.GameInput.Instance;
var cast = typeof(AbilityCaster).GetMethod("Cast");
Vector2 pm = player.transform.position;

sb.Append("player=").Append(player.name);

// 等待 Id 技能冷却结束
var cooldown = typeof(AbilityCaster).GetField("instance", BindingFlags.NonPublic | BindingFlags.Instance)
    .GetValue(caster);
var runtime = cooldown.GetType().GetProperty("Abilities").GetValue(cooldown);
var getCd = runtime.GetType().GetMethod("GetCooldownRemaining");
for (int i = 0; i < 200; i++)
{
    float remain = (float)getCd.Invoke(runtime, new object[] { Ring.Abilities.AbilitySlot.Id });
    if (remain <= 0f) break;
    Thread.Sleep(100);
}
float cdNow = (float)getCd.Invoke(runtime, new object[] { Ring.Abilities.AbilitySlot.Id });
sb.Append(" cdId=").Append(cdNow.ToString("0.00"));

// 角色强制朝左，鼠标注入到右侧
body.SetFacing(new Vec2(-1f, 0f));
Thread.Sleep(100);
var t = typeof(Ring.Inputs.GameInput);
t.GetField("aimWorldPoint", BindingFlags.NonPublic | BindingFlags.Instance)
    .SetValue(input, new Vector2(pm.x + 3f, pm.y + 0.3f));
t.GetField("aimValid", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(input, true);
sb.Append(" facing=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
  .Append(" aimInjected=").Append(input.HasValidAim)
  .Append(" aim=(").Append(input.AimWorldPoint.x.ToString("0.00")).Append(",")
  .Append(input.AimWorldPoint.y.ToString("0.00")).Append(")");

Vec2 captured = default;
bool gotEvent = false;
Action<SkillCastEvent> handler = e =>
{
    if (e.CasterId == player.Id && e.Slot == Ring.Abilities.AbilitySlot.Id)
    {
        captured = e.AimPoint;
        gotEvent = true;
    }
};
CombatEvents.OnSkillCast += handler;

bool ok = (bool)cast.Invoke(caster, new object[] { Ring.Abilities.AbilitySlot.Id });
Thread.Sleep(200);
CombatEvents.OnSkillCast -= handler;

sb.Append("\n  cast Id ok=").Append(ok)
  .Append(" facingAfter=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
  .Append(" eventAim=").Append(gotEvent ? captured.ToString() : "none");

return sb.ToString();
