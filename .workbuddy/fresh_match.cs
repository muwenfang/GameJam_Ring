using UnityEngine;
using Ring.Flow;

var f = GameFlow.Instance;
if (f == null) return "no flow";
bool back = f.ReturnToMenu();
System.Threading.Thread.Sleep(600);
bool started = f.StartMatch();
return "returnToMenu=" + back + " startMatch=" + started + " state=" + f.State;
