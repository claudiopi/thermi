// Gives a process the session THERMI_TESTS_SESSION names, as getsid answers it to the process itself: .NET scopes its
// named mutexes by session, and coverage's, which one process at a time writes its hits under, are then the tests' own.
#define _GNU_SOURCE
#include <dlfcn.h>
#include <stdlib.h>
#include <unistd.h>

pid_t getsid(pid_t pid)
{
    const char *session = getenv("THERMI_TESTS_SESSION");
    if (session != NULL && (pid == 0 || pid == getpid()))
    {
        return (pid_t)atol(session);
    }

    pid_t (*real)(pid_t) = (pid_t (*)(pid_t))dlsym(RTLD_NEXT, "getsid");
    return real(pid);
}
