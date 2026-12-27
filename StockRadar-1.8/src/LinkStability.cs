using System;

namespace StockRadar
{
    // One observation can be the old row during a redraw. Only a second, nearby
    // observation of the same code, source and channel may trigger a passive action.
    internal sealed class LinkStability
    {
        LinkWindow candidate;
        string symbol,channel;
        long stamp;
        bool review;

        internal void Clear()
        {
            candidate=null;
            symbol=channel=null;
            stamp=0;
        }

        internal bool Confirm(LinkWindow source,string code,LinkReadResult result,long milliseconds)
        {
            bool stable=LinkReader.Same(candidate,source) && symbol==code && channel==result.Channel &&
                review==result.Review && milliseconds>stamp && milliseconds-stamp<=4000;
            candidate=source;
            symbol=code;
            channel=result.Channel;
            review=result.Review;
            stamp=milliseconds;
            return stable;
        }
    }
}
