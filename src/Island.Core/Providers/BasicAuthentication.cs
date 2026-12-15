using System;
using System.Net.Http.Headers;
using System.Text;

namespace Island.Core.Providers;

public static class BasicAuthentication
{
    public static AuthenticationHeaderValue Create(string username, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
}
