// Read/write this mod's own data edits (not a dump of the game database).
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Meitou.Data.Fcs;
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var opt=new JsonSerializerOptions{WriteIndented=true,IncludeFields=true,PreferredObjectCreationHandling=JsonObjectCreationHandling.Populate,PropertyNameCaseInsensitive=false};
if(args.Length!=3)throw new ArgumentException("export|build input output");
if(args[0]=="export"){
 var f=FcsReader.ReadFile(args[1]); if(f.Records.SelectMany(r=>r.Instances).Any()||f.Records.Count>100||f.Records.Any(r=>r.Vector3S.Count+r.Vector4S.Count!=0))throw new InvalidDataException("not the expected standalone mod edits");
 File.WriteAllText(args[2],JsonSerializer.Serialize(f,opt));
}else if(args[0]=="build")FcsWriter.WriteFile(JsonSerializer.Deserialize<FcsFile>(File.ReadAllText(args[1]),opt)!,args[2]);else throw new ArgumentException();
