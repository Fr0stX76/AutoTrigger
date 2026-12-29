using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AutoTrigger
{
    internal static class CommandPipe
    {
        public static NamedPipeServerStream CreateSecured(string name)
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(AllowedSid(), PipeAccessRights.FullControl, AccessControlType.Allow));
            // Network logons are denied outright: the pipe is for this PC only.
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            return new NamedPipeServerStream(name, PipeDirection.InOut, CommandServer.MaxInstances, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 0, 0, security);
        }

        // An elevated AutoTrigger answers only programs that are elevated too: the user's own SID would let any
        // program the user runs without elevation make it act with administrator rights.
        private static SecurityIdentifier AllowedSid()
        {
            using (WindowsIdentity user = WindowsIdentity.GetCurrent())
            {
                bool elevated = new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
                return elevated ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : user.User;
            }
        }
    }
}
