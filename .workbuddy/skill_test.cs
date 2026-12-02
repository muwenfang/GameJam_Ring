using System.Reflection;
using System.Text;
using UnityEngine;
using Ring.Combat;
using Ring.Flow;

var sb = new StringBuilder();
var flow = GameFlow.Instance;
sb.Append("isPlaying=").Append(Application.isPlaying);
sb.Append(" state=").Append(flow != null ? flow.State.ToString() : "null");

var player = flow != null ? flow.Player : null;
if (player == null)
{
    sb.Append(" | player=null");
    return sb.ToString();
}

var body = player.Body;
var caster = player.GetComponent<AbilityCaster>();
var input = Ring.Inputs.GameInput.Instance;
sb.Append(" | player=").Append(player.name);
sb.Append(" caster=").Append(caster != null);
sb.Append(" facing=").Append(body.FacingVector).Append(" sign=").Append(body.FacingSign);

MethodInfo cast = caster != null ? typeof(AbilityCaster).GetMethod("Cast") : null;

// 注入「鼠标在角色左侧」：旧版技能会因此朝左；现在应完全忽略鼠标�?if (input != null)
{
    var t = typeof(Ring.Inputs.GameInput);
    Vector2 pm = player.transform.position;
    t.GetField("aimWorldPoint", BindingFlags.NonPublic | BindingFlags.Instance)
        .SetValue(input, new Vector2(pm.x - 3f, pm.y + 0.3f));
    t.GetField("aimValid", BindingFlags.NonPublic | BindingFlags.Instance)
        .SetValue(input, true);
    sb.Append(" | aimInjected=").Append(input.HasValidAim)
      .Append(" aim=(").Append(input.AimWorldPoint.x.ToString("0.00")).Append(",")
      .Append(input.AimWorldPoint.y.ToString("0.00")).Append(")");
}

var slots = new[] { Ring.Abilities.AbilitySlot.Id, Ring.Abilities.AbilitySlot.Ego, Ring.Abilities.AbilitySlot.Superego };
foreach (var slot in slots)
{
    Vec2 before = body.FacingVector;
    int beforeSign = body.FacingSign;
    bool ok = false;
    if (cast != null)
    {
        ok = (bool)cast.Invoke(caster, new object[] { slot });
    }

    Vec2 after = body.FacingVector;
    sb.Append("\n  cast ").Append(slot).Append(" ok=").Append(ok)
      .Append(" before=").Append(before).Append("/").Append(beforeSign)
      .Append(" after=").Append(after).Append("/").Append(body.FacingSign);
}

return sb.ToString();
