using System;
using System.Collections.Generic;

namespace FernSperre
{
    static class WindowControlTests
    {
        static void Validate(bool expected, string action, params object[] fields)
        {
            var r = Json.Obj(fields);
            r["action"] = action;
            if (WindowControl.Valid(r) != expected) throw new Exception("Unexpected policy for " + action);
            Console.WriteLine("OK   " + (expected ? "accept " : "reject ") + action);
        }

        static void Main()
        {
            Validate(true,"request","h",1);
            Validate(false,"request","h",0);
            Validate(false,"tap","h",1,"x",0);
            Validate(true,"tap","h",1,"x",0,"y",10000);
            Validate(false,"tap","h",1,"x",-1,"y",0);
            Validate(false,"tap","h",1,"x",1.3,"y",0);
            Validate(false,"tap","h",1,"x",1,"y",10001);
            Validate(true,"text","h",1,"text","Grüße 👋\nDanke!");
            Validate(false,"text","h",1,"text","x\u001b");
            Validate(false,"text","h",1,"text","");
            Validate(false,"copy","h",1,"text",new string('x',2049));
            Validate(false,"keys","h",1);
            Validate(false,"readClipboard","h",1);
        }
    }
}
