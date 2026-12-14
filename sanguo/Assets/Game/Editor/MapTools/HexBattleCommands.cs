#if UNITY_EDITOR
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Presentation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static class HexBattleCommands
    {
        private const string Root = "Sanguo/Battle/Hex City/";
        private const string Door = "frontier:south";

        [MenuItem(Root+"Stop team 1")] public static void StopFirst() => Invoke("stop",0);
        [MenuItem(Root+"Stop team 2")] public static void StopSecond() => Invoke("stop",1);
        [MenuItem(Root+"Open south gate")] public static void Open() => Invoke(Door,(int)GateStatus.Open);
        [MenuItem(Root+"Close south gate")] public static void Close() => Invoke(Door,(int)GateStatus.Closed);
        [MenuItem(Root+"Break south gate")] public static void BreakGate() => Invoke(Door,(int)GateStatus.Destroyed);
        [MenuItem(Root+"Seal south ramp")] public static void SealSouth() => Invoke("ridge:south",0);
        [MenuItem(Root+"Restore south ramp")] public static void RestoreSouth() => Invoke("ridge:south",1);
        [MenuItem(Root+"Seal north ramp")] public static void SealNorth() => Invoke("ridge:north",0);
        [MenuItem(Root+"Restore north ramp")] public static void RestoreNorth() => Invoke("ridge:north",1);

        private static void Invoke(string id,int value)
        {
            var field = Application.isPlaying ? Object.FindAnyObjectByType<WorldTroops>()?.Session : null;
            if (field==null)
            {
                Debug.LogWarning("Start FourBiomesWorld in Play Mode.");
                return;
            }
            int revision = field.nav.NavRevision;
            bool accepted = id=="stop" ? field.Stop(value,field.Epoch) :
                id==Door ? field.nav.RequestGateStatus(id,(GateStatus)value) :
                field.nav.SetRampAccess(id,value==1,revision);
            bool pending=field.nav.State.gates.TryGetValue(id,out var gate) && gate.pendingClose;
            Debug.Log($"HexCity tick={field.Tick} epoch={field.Epoch} target={id} value={value} revision={revision}->{field.nav.NavRevision} accepted={accepted} pending={pending}");
        }
    }
}
#endif
