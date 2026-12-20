using System;
using System.IO;
using System.Collections.Generic;
namespace FernSperre
{
    static class ShareTests
    {
        static int count;
        static void Assert(bool ok) { if (!ok) throw new Exception("Test failed at " + (count + 1)); count++; }
        static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                File.WriteAllText(Path.Combine(root, "Doc.txt"), "hello");
                var share = new FolderShare(root);
                foreach (var name in new[] { "../other.txt", "a\\b.txt", ".env", "x.cmd", "C:/file.txt", "CON.txt", "a.txt:evil", "folder//test.txt", "/etc/test.txt", "a/../t.txt" })
                    Assert(share.Call(Json.Obj("action","put","path",name,"offset",0,"data","SGk=","done",true)).Bool("ok") == false);
                Assert(share.Call(Json.Obj("action","get","path","Doc.txt","offset",0)).Str("data") == "aGVsbG8=");
                Assert(share.Call(Json.Obj("action","put","path","Doc.txt","offset",0,"data","SGk=","done",true)).Bool("ok") == false);
                Assert(File.ReadAllText(Path.Combine(root,"Doc.txt")) == "hello");
                Assert(share.Call(Json.Obj("action","put","path","Doc.txt","offset",0,"conflict","skip","data","SGk=","done",true)).Bool("skipped")==true);
                var copy = share.Call(Json.Obj("action","put","path","Doc.txt","offset",0,"conflict","version","data","SGk=","done",false));
                Assert(copy.Str("path") == "Doc (2).txt");
                Assert(share.Call(Json.Obj("action","put","path",copy.Str("path"),"offset",2,"data","IQ==","done",true)).Bool("ok")==true);
                Assert(File.ReadAllText(Path.Combine(root,"Doc (2).txt"))=="Hi!");
                Assert(File.ReadAllText(Path.Combine(root,"Doc.txt"))=="hello");
                Assert(share.Call(Json.Obj("action","put","path","Sub/n.txt","offset",0,"data","SGk=","done",false)).Bool("ok")==true);
                Assert(!File.Exists(Path.Combine(root,"Sub","n.txt")));
                Assert(share.Call(Json.Obj("action","put","path","Sub/n.txt","offset",3,"data","IQ==","done",true)).Bool("ok")==false);
                Assert(share.Call(Json.Obj("action","put","path","Sub/n.txt","offset",2,"data","IQ==","done",true)).Bool("ok")==true);
                Assert(File.ReadAllText(Path.Combine(root,"Sub","n.txt"))=="Hi!");
                Assert(share.Call(Json.Obj("action","put","path","Sub/tmp.txt","offset",0,"data","SGk=","done",false)).Bool("ok")==true);
                Assert(share.Call(Json.Obj("action","cancel","path","Sub/tmp.txt")).Bool("ok")==true);
                Assert(Directory.GetFiles(Path.Combine(root,"Sub"),"*.part").Length==0);
                Assert(share.Call(Json.Obj("action","cancel","path","Doc.txt")).Bool("ok")==false);
                Assert(File.Exists(Path.Combine(root,"Doc.txt")));
                Assert(share.Call(Json.Obj("action","rename","path","Sub/n.txt","name","bad.exe")).Bool("ok")==false);
                Assert(share.Call(Json.Obj("action","rename","path","Sub/n.txt","name","test.txt")).Bool("ok")==true);
                Assert(share.Call(Json.Obj("action","rename","path","Sub/test.txt","name","n.txt")).Bool("ok")==true);
                Assert(share.Call(Json.Obj("action","trash","path","Doc.txt")).Bool("ok")==false);
                Assert(share.Call(Json.Obj("action","trash","path","Sub/n.txt")).Bool("ok")==true);
                Assert(share.Call(Json.Obj("action","restore","path","Sub/n.txt")).Bool("ok")==true);
                Assert(File.ReadAllText(Path.Combine(root,"Sub","n.txt"))=="Hi!");
                share.Dispose();
                Assert(share.Call(Json.Obj("action","get","path","Doc.txt","offset",0)).Bool("ok")==false);
                Console.WriteLine("Passed " + count + " share checks");
            } finally { Directory.Delete(root,true); }
        }
    }
}
