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

sb.Append("player=").Append(player.name).Append(" facing=").Append(body.FacingVector)
  .Append(" sign=").Append(body.FacingSign);

void InjectAim(float dx)
{
    var t = typeof(Ring.Inputs.GameInput);
    t.GetField("aimWorldPoint", BindingFlags.NonPublic | BindingFlags.Instance)
        .SetValue(input, new Vector2(pm.x + dx, pm.y + 0.3f));
    t.GetField("aimValid", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(input, true);
}

// 轮询等待上一次施法结束（castPhase 回到 None 或超时）
void WaitIdle(int maxMs)
{
    var phaseField = typeof(AbilityCaster).GetField("castPhase", BindingFlags.NonPublic | BindingFlags.Instance);
    for (int i = 0; i < maxMs / 100; i++)
    {
        Thread.Sleep(100);
        object phase = phaseField != null ? phaseField.GetValue(caster) : null;
        if (phase == null || phase.ToString() == "None") return;
    }
}

var slots = new[] { Ring.Abilities.AbilitySlot.Id, Ring.Abilities.AbilitySlot.Ego, Ring.Abilities.AbilitySlot.Superego };

// A 段：角色朝右，鼠标注入在左侧
InjectAim(-3f);
WaitIdle(2500);
foreach (var slot in slots)
{
    Vec2 before = body.FacingVector;
    bool ok = (bool)cast.Invoke(caster, new object[] { slot });
    Thread.Sleep(250);
    sb.Append("\n  A cast ").Append(slot).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(body.FacingSign)
      .Append(" after=").Append(body.FacingVector).Append("/").Append(body.FacingSign)
      ;
    WaitIdle(2500);
    Thread.Sleep(300);
}

// B 段：把角色强制转向左，鼠标注入在右侧
body.SetFacing(new Vec2(-1f, 0f));
Thread.Sleep(200);
InjectAim(3f);
WaitIdle(2500);
sb.Append("\n  B facingForced=").Append(body.FacingVector).Append("/").Append(body.FacingSign);
foreach (var slot in slots)
{
    Vec2 before = body.FacingVector;
    bool ok = (bool)cast.Invoke(caster, new object[] { slot });
    Thread.Sleep(250);
    sb.Append("\n  B cast ").Append(slot).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(body.FacingSign)
      .Append(" after=").Append(body.FacingVector).Append("/").Append(body.FacingSign);
    if (ok)
    {
        break;
    }
    WaitIdle(2500);
    Thread.Sleep(300);
}

return sb.ToString();


