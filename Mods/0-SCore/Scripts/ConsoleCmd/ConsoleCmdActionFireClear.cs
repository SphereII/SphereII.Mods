
using System.Collections.Generic;
using UAI;


public class ConsoleCmdActionFireClear : ConsoleCmdAbstract
{
    // Runs on the server, which owns the fire state. Clearing only a client's copy let the
    // server's next update re-send every burning block. Reset() tells the clients.
    public override bool IsExecuteOnClient
    {
        get { return false; }
    }

    public override string[] getCommands()
    {
        return new string[]
        {
            "fireclear"
        };
    }

    public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
    {
        if (FireManager.Instance == null || !FireManager.Instance.Enabled)
        {
            SdtdConsole.Instance.Output("Fire Manager is not enabled.");
            return;
        }

        FireManager.Instance.Reset();
        SdtdConsole.Instance.Output("All fires cleared.");
    }

    public override string getDescription()
    {
        return "SCore: Clears the Fire cache.";
    }
}