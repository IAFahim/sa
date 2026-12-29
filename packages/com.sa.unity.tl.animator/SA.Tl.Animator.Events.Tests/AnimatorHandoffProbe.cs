using System;
using UnityEngine;

namespace SA.Tl.Tests
{
    public sealed class AnimatorHandoffProbe : StateMachineBehaviour
    {
        public Action Enter;

        public override void OnStateEnter(Animator animator, AnimatorStateInfo state, int layer)
        {
            var callback = Enter;
            Enter = null;
            callback?.Invoke();
        }
    }
}
