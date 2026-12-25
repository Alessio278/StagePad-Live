namespace StagePad.Core;

// A stale timestamp after a machine-wide pause is not sufficient evidence to kill a child.
// Require consecutive unhealthy observations while the supervisor itself is running.
public sealed class WatchdogHealth
{
    public const long TimeoutMs=30000, ConfirmationMs=5000, MaximumProbeGapMs=5000;
    private long? lastObservation, unhealthySince;
    public long UnhealthyDurationMs {get;private set;}
    public void Reset(){lastObservation=unhealthySince=null;UnhealthyDurationMs=0;}
    public bool Observe(long now,long heartbeat,bool deviceAndRenderStalled=false)
    {
        if(lastObservation is long last && (now<last || now-last>MaximumProbeGapMs))Reset();
        lastObservation=now;
        bool missing=heartbeat<=0;
        bool stale=!missing && (now-heartbeat>TimeoutMs || deviceAndRenderStalled);
        if(!missing && !stale){unhealthySince=null;UnhealthyDurationMs=0;return false;}
        unhealthySince??=now;UnhealthyDurationMs=now-unhealthySince.Value;
        return UnhealthyDurationMs>=TimeoutMs || stale && UnhealthyDurationMs>=ConfirmationMs;
    }
}
