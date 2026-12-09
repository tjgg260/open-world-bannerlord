using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_model_reattach: the game-free part (xUnit). On 1.5.7 a rule ("model") is a stack: CampaignGameStarter.AddModel
    /// initialises each new model with the previous one as its BaseModel, and the game asks the top one (the last loaded).
    /// Our rule lines are postfixes on native's Default* methods, so they count only when a call reaches native's method.
    /// One rule method's walk, top model first, decides where a call ends.
    /// </summary>
    public static class ModelReattachRules
    {
        /// <summary>How one model's override of the method behaves (read from its IL).</summary>
        public enum Kind
        {
            /// <summary>native's own class (Default*): our postfix is on it.</summary>
            Native,
            /// <summary>the class does not override the method: its game parent's (native) method runs.</summary>
            Inherit,
            /// <summary>it calls the native method it derives from (base.X): native runs, the models below are skipped.</summary>
            Base,
            /// <summary>it calls the next model down (BaseModel.X, or a previous model it stored itself).</summary>
            Stack,
            /// <summary>it calls neither: the call ends here, native never runs.</summary>
            Replace,
        }

        /// <summary>
        /// Walks the stack from the top. Returns the index (top = 0) of the model where the call ends without reaching native
        /// (where our postfix has to be attached), or -1 when native runs (our postfix already counts) or the stack is empty.
        /// A Stack at the bottom with nothing under it calls nothing we can see: no attach.
        /// </summary>
        public static int CutAt(IReadOnlyList<Kind> topDown)
        {
            for (int i = 0; i < topDown.Count; i++)
            {
                switch (topDown[i])
                {
                    case Kind.Native:
                    case Kind.Inherit:
                    case Kind.Base:
                        return -1;
                    case Kind.Replace:
                        return i;
                }
            }
            return -1;
        }

        /// <summary>The kind of one override from what its body calls: <paramref name="callsVirtualSameName"/> on a game model type
        /// (BaseModel.X or a stored previous model), <paramref name="callsBaseSameName"/> non-virtually on a game type (base.X).</summary>
        public static Kind Classify(bool overridden, bool declaredByGame, bool callsVirtualSameName, bool callsBaseSameName)
        {
            if (!overridden) return Kind.Inherit;
            if (declaredByGame) return Kind.Native;
            if (callsVirtualSameName) return Kind.Stack;
            if (callsBaseSameName) return Kind.Base;
            return Kind.Replace;
        }
    }
}
