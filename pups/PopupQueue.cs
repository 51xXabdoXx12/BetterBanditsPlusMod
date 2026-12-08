using System;
using System.Collections.Generic;

namespace BetterBandits
{
    // طابور مشترك: نافذة واحدة مفتوحة بنفس الوقت، والباقي ينتظر
    public static class PopupQueue
    {
        private static readonly Queue<Action> _pending = new Queue<Action>();
        public static bool IsBusy { get; private set; }

        // إذا ما فيه نافذة مفتوحة تشتغل الآن، غير كذا تنتظر في الطابور
        public static void Request(Action show)
        {
            if (show == null) return;
            if (IsBusy) { _pending.Enqueue(show); return; }
            IsBusy = true;
            show();
        }
        // يحجز الشاشة إذا كانت فاضية، ويرجع false إذا فيه نافذة مفتوحة
        public static bool TryBegin()
        {
            if (IsBusy) return false;
            IsBusy = true;
            return true;
        }
        // تستدعيها النافذة لما تنغلق (أو لما تفشل قبل ما تفتح)
        public static void Done()
        {
            if (!IsBusy) return;
            IsBusy = false;
            if (_pending.Count > 0)
            {
                Action next = _pending.Dequeue();
                Request(next);
            }
        }
    }
}