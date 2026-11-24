using System;
using LegacyTls13;

class Program
{
    static void Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("Usage: Example.exe <path-to-ca-bundle.pem>"); return; }
        var client = new Tls13Client(args[0]);
        try { Console.WriteLine(client.Get("https://example.com/")); }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    }
}
