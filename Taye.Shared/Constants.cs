using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Taye.Shared
{
    public static class Constants
    {
        public static readonly string DefaultUserName = "Taye";

        public static string NormalizeUserId(string? userId)
            => string.IsNullOrWhiteSpace(userId) ? DefaultUserName : userId.Trim();
    }
}
