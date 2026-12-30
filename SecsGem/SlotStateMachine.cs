namespace SecsGem;
//Couple things i want to note:
//Stat machine use a table because nested if's make it easy to lose context
// 4 main states: Idle, Setup, Running, Alarm
// 5 functions to map -> Reset, Fault, Load, Start, Finish
/// <summary>What a tool can be doing.</summary>
public enum SlotPhase 
{
     Idle=0,
     Setup=1,
     Running=2,
     Alarm =3  
}

/// <summary>What can happen to a tool.</summary>
public enum SlotStateEvent
{  
    //im chosing to hard codee for these inc case substates are added, enums dont shift automatically, a hard lesson learned in the past
    Load= 0 , 
    Start= 1 ,
    Finish= 2,
    Fault = 3,
    Reset = 4
}

/// <summary>Keeps track of a tool's state and refuses events that make no sense in it.</summary>
//sealed is to make sure nobody can inherit from it and change the rules
public sealed class SlotStateMachine
{

    /// <summary>The state the tool is in now. A new tool is Idle.</summary>
    public SlotPhase State { get; private set; } = SlotPhase.Idle;
    /// <summary>Every state so far, oldest first, starting with Idle.</summary>
    //empty list to add history
    //read only so other methods dont change it _event log is the real writeable one and the other methods call a Refernce to it via EventLog
    private readonly List<SlotPhase> _eventLog = new() {SlotPhase.Idle};
    public IReadOnlyList<SlotPhase> EventLog => _eventLog;

    /// <summary>Moves to the next state and returns true. An event that isn't allowed changes nothing and returns false.</summary>
    // public bool Handle(SlotStateEvent slotEvent)
    // {
    //     if(slotEvent == SlotStateEvent.Fault && State == SlotPhase.Running)
    //     {
    //         _eventLog.Add(this.State);
    //         State= SlotPhase.Alarm;
    //         return true;
    //     }
    //     if(slotEvent== SlotStateEvent.Reset && State == SlotPhase.Alarm)
    //     {
    //         _eventLog.Add(this.State);
    //         State=SlotPhase.Idle;
    //         return true;
    //     }
        
    //     return false;
    // }

    ///Had to rewrite method because i dont want 

    public bool Handle(SlotStateEvent slotEvent)
    {
        //easy use dictionary lookup if it works we know its a legal state move otherwise return flase

        if(!_StateMoves.TryGetValue((State, slotEvent), out var lookupState))
        {
            return false;
        }
        else
        {
            //log after changing state and capture idle at start
   
            this.State=lookupState;
            _eventLog.Add(this.State);
            return true;
        }

    }
    // to chain ifs together so making a table from a dictionary
    private static readonly Dictionary<(SlotPhase,SlotStateEvent), SlotPhase> _StateMoves= new()
    {
        [(SlotPhase.Idle, SlotStateEvent.Load)] = SlotPhase.Setup,
        [(SlotPhase.Idle, SlotStateEvent.Fault)] = SlotPhase.Alarm,
        [(SlotPhase.Setup, SlotStateEvent.Start)] = SlotPhase.Running,
        [(SlotPhase.Setup, SlotStateEvent.Fault)] = SlotPhase.Alarm,       
        [(SlotPhase.Running, SlotStateEvent.Finish)] = SlotPhase.Idle,
        [(SlotPhase.Running, SlotStateEvent.Fault)] = SlotPhase.Alarm,    
        [(SlotPhase.Alarm, SlotStateEvent.Reset)] = SlotPhase.Idle,    
    };
}
