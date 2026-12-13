using System.Text;
using System.Xml.Linq;
namespace G7Pro;

internal static partial class Verification
{
    private sealed class Rules(HideRules state) : IHideRules
    {
        public HideRules State = state;
        public HideRules Read() => State;
        public void Active(bool value) => throw new Exception("unexpected activation");
        public void Inverse(bool value) => throw new Exception("unexpected mode");
        public void Devices(string[] values) => throw new Exception("unexpected devices");
        public void Apps(string[] values) => throw new Exception("unexpected apps");
        public void Dispose() { }
    }
    private static void TestChanges()
    {
        var dir = Path.Combine(Path.GetTempPath(),"P2W-game-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        static void Reject(Action action)
        {
            try { action(); } catch (InvalidOperationException) { return; }
            throw new Exception("unsafe game write accepted");
        }
        try
        {
            var old = Profiles.Forza;
            var updated = old with { Range=540 };
            Require(GameProfile.ForOutput(old,updated,60,default,true)==old &&
                GameProfile.ForOutput(old,updated,0,new() { Throttle=200 },true)==old &&
                GameProfile.ForOutput(old,updated,0,default,false)==old &&
                GameProfile.ForOutput(old,updated,0,default,true)==updated &&
                GameProfile.ForOutput(old,null,60,default,true)==null,"neutral tuning application");
            var fake = new Rules(new(false,false,[],[]));
            var controls = new InputIsolation(dir,()=>fake);
            Require(!controls.HasExternalRules(),"unused driver");
            foreach (var state in new HideRules[] { new(false,false,["foreign"],[]), new(false,false,[],["existing"]), new(true,false,[],[]), new(false,true,[],[]) })
            {
                fake.State = state;
                Require(controls.HasExternalRules(),"external rules including disabled");
                Reject(()=>controls.Change(Profiles.Forza,null,true,running:_=>false));
                Require(fake.State==state && !Directory.EnumerateFiles(dir).Any(),"no takeover");
            }
            Console.WriteLine("PASS: untouched inactive and active HidHide rules, inverse mode and foreign app/device lists");
            foreach (var guide in new[]{"fh5","beam"})
            {
                var reference = Profiles.Forza with { Id=Guid.NewGuid().ToString("N"), Guide=guide, Allowed=false, Process=guide+".exe" };
                new Profiles(dir).Save(reference);
                Require(new Profiles(dir).Games.Single(x=>x.Id==reference.Id).Guide==guide, "guide persistence");
                Reject(()=>GameConfig.FileName(reference));
                Reject(()=>new Profiles(dir).Save(reference with { Allowed=true }));
            }
            foreach (var g in new[]{Profiles.Forza,Profiles.Truck})
            {
                bool forza = g.Id == "fh4";
                string path = Path.Combine(dir, GameConfig.FileName(g));
                string initial = forza ? "<profiles><other name='test'/>" +
                    GameConfig.Asset("ForzaWheel.xml").Replace("Index=\"0\" InvertAxis=\"0\"","Index=\"0\" InvertAxis=\"1\"")
                        .Replace("Index=\"1\" InvertAxis=\"0\"","Index=\"1\" InvertAxis=\"1\"")
                        .Replace("Button\" Index=\"4\"", "Button\" Index=\"8\"") + "</profiles>" :
                    "SiiNunit\n config_lines[1]: \"device joy a|{BEAD1234-0000}\"\n" +
                    GameConfig.Asset("TruckBindings.sii").Replace("joy.x","joy.rx").Replace("joy.y","joy.ry").Replace("keyboard.h?0","keyboard.k?0");
                File.WriteAllText(path,initial,new UTF8Encoding(true));
                var bytes = File.ReadAllBytes(path);
                var plan = GameConfig.Prepare(g,path,dir,1);
                Require(plan.Changed && plan.Difference().Contains("− ") && !GameConfig.Backups(path,dir).Any(),"preview read-only");
                Reject(()=>GameConfig.Commit(plan,_=>true));
                File.AppendAllText(path," ");
                Reject(()=>GameConfig.Commit(plan,_=>false));
                File.WriteAllBytes(path,bytes);
                Require(GameConfig.Commit(plan,_=>false),"single axis patch");
                var first = File.ReadAllBytes(path);
                var text = File.ReadAllText(path);
                Require(first.AsSpan().StartsWith(Encoding.UTF8.Preamble) && !GameConfig.Prepare(g,path,dir,1).Changed &&
                    (forza ? text.Contains("Button\" Index=\"8\"") && text.Contains("Index=\"1\" InvertAxis=\"1\"") && text.Contains("<other name='test'/>") :
                    text.Contains("keyboard.k?0") && text.Contains("joy.ry")), "custom button, other axis, BOM preserved");
                var before = GameConfig.Backups(path,dir).Single();
                Require(GameConfig.Commit(GameConfig.Prepare(g,path,dir,2),_=>false),"second axis");
                var second = File.ReadAllBytes(path);
                Require(GameConfig.Commit(GameConfig.Prepare(g,path,dir,0,before),_=>false) &&
                    bytes.SequenceEqual(File.ReadAllBytes(path)), "byte restore");
                var history = GameConfig.Backups(path,dir);
                Require(history.Length == 3 && File.ReadAllBytes(history[0].File).SequenceEqual(second),"restore itself reversible");
                File.AppendAllText(before.File,"x");
                Reject(()=>GameConfig.Prepare(g,path,dir,0,before));
                File.WriteAllBytes(path+".g7pro.bak",first);
                Require(GameConfig.Prepare(g,path,dir,0,GameConfig.Backups(path,dir).Last()).After.SequenceEqual(first),"legacy backup");
                var full = GameConfig.Prepare(g,path,dir,0);
                Require(GameConfig.Commit(full,_=>false) && !GameConfig.Prepare(g,path,dir,0).Changed,"legacy full idempotent");
            }
            Console.WriteLine("PASS: FH4/ETS2 selective patch, preview race, per-operation backups, tamper rejection, exact restore, legacy full");
        }
        finally { Directory.Delete(dir,true); }
    }
}
