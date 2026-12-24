#include <pthread.h>
#include <sched.h>
// Thread.Priority in a page. The runtime's own pthread_getschedparam (mini-wasm.c, .NET 11.0.1) ends the program with g_error. In a
// page that only throws a JavaScript object through the runtime, which leaves its list of frames broken, and a later garbage
// collection can run in a circle for good. The linker sends the calls here (--wrap): a page has one thread, so a priority means nothing.
int __wrap_pthread_getschedparam(pthread_t thread, int *policy, struct sched_param *param)
{
	*policy = SCHED_OTHER;
	param->sched_priority = 0;
	return 0;
}
