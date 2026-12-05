using System.Collections.Generic;
using Ring.Characters;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Ring.Flow
{
    /// <summary>
    /// 调试用推进器，只保留手动处决键：K 处决玩家、L 处决一个人机。
    ///
    /// 12-05 修订：删掉了「自动补牌 / 自动处决」这两个加速对局的功能。
    /// 它们会周期性给角色发牌并额外敲一次随机钟声（Trait/Skill/Position），
    /// 导致对局里的钟声频率远高于正常的 30 秒倒计时；正常对局只应有两种钟声来源：
    ///   1）有人死亡 → 必定敲位置钟声，只交换位置；
    ///   2）30 秒倒计时归零 → 敲一次随机钟声，这时才可能替换特质/技能。
    ///
    /// 真正的战斗与集齐流程都应由对局自身推进，这个组件不再改动任何牌或钟声。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/调试推进 MatchDirector")]
    public sealed class MatchDirector : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("游戏流程控制器；留空时自动取 GameFlow.Instance。")]
        private GameFlow gameFlow;

        [SerializeField]
        [Tooltip("是否在 Play 时自动点一次「开始游戏」。")]
        private bool autoStartOnPlay;

        [Header("调试键")]
        [SerializeField]
        [Tooltip("是否启用 K / L 调试键。")]
        private bool debugKeysEnabled = true;

        [SerializeField]
        [Tooltip("处决玩家（看失败界面）。")]
        private KeyCode killPlayerKey = KeyCode.K;

        [SerializeField]
        [Tooltip("处决一个人机。")]
        private KeyCode executeOpponentKey = KeyCode.L;

        private void Start()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
            }

            if (autoStartOnPlay && gameFlow != null)
            {
                gameFlow.StartMatch();
            }
        }

        private void Update()
        {
            if (gameFlow == null || !debugKeysEnabled)
            {
                return;
            }

            if (Input.GetKeyDown(killPlayerKey))
            {
                KillPlayer();
            }

            if (Input.GetKeyDown(executeOpponentKey))
            {
                ExecuteOneOpponent();
            }
        }

        private void ExecuteOneOpponent()
        {
            MatchSpawner spawner = gameFlow.Spawner;
            if (spawner == null)
            {
                return;
            }

            var candidates = new List<CharacterInstance>();
            for (int i = 0; i < spawner.Instances.Count; i++)
            {
                CharacterInstance character = spawner.Instances[i];
                if (character != null && !character.IsPlayer && !character.IsDead
                    && character.Participant != null && character.Participant.IsInPlay)
                {
                    candidates.Add(character);
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }

            CharacterInstance target = candidates[Random.Range(0, candidates.Count)];
            Debug.Log("[调试] 处决 " + target.DisplayName + "。", this);
            target.Kill();
        }

        private void KillPlayer()
        {
            CharacterInstance player = gameFlow.Player;
            if (player != null && !player.IsDead)
            {
                player.Kill();
            }
        }
    }
}
