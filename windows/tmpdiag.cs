using ProximitePC.Engine;
var s = new ProximitySettings { ConfirmLoinSec = 10, ConfirmTendanceSec = 2, PenteTendance = -1.5 };
var e = new ProximityEngine(s, 0);
for (double t = 0; t <= 55; t += 0.5) {
  e.AddSample(t, t < 40 ? -60 : -90);
  var snap = e.Evaluate(t);
  if (t >= 38 && t <= 55)
    Console.WriteLine($"{t:F1} etat={snap.Etat} dec={snap.Decision} haut={snap.Haut} bas={snap.Bas} pente={snap.Pente} tend={snap.TendanceDescendante} conf={snap.ConfirmEcoule}/{snap.ConfirmRequis} sous={snap.SousLoin}");
}
