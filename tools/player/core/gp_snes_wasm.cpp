/* gp_snes_wasm.cpp: what the SNES core needs in the browser player (wasm32-wasi), which runs on one thread and is built without C++
 * exception support (-fignore-exceptions):
 *   threads     Mednafen's MThreading for one thread. Only the multithreaded PPU renderer and MSU1's stream reader start threads; the
 *               browser uses the single-threaded renderer (gp_emu.c opts_snes) and is never given an MSU1 file, so Thread_Create is
 *               never reached (it stops the player if it is). Mutexes, condition variables and semaphores are counters that never wait.
 *   exceptions  the core's throw (a game it cannot take, a damaged state) stops the player; gp_snes.cpp refuses those cases before the
 *               call. */
#include <mednafen/mednafen.h>
#include <mednafen/MThreading.h>
#include <cstdlib>

namespace Mednafen { namespace MThreading {
struct Thread { int unused; };
struct Mutex { int locked; };
struct Cond { int unused; };
struct Sem { int count; };
Thread *Thread_Create(int (*fn)(void *), void *data, const char *debug_name) { (void)fn; (void)data; (void)debug_name; std::abort(); }
void Thread_Wait(Thread *thread, int *status) { (void)thread; if (status) *status = 0; }
uintptr_t Thread_ID(void) { return 1; }
uint64 Thread_SetAffinity(Thread *thread, uint64 mask) { (void)thread; (void)mask; return 0; }
Mutex *Mutex_Create(void) { return new Mutex{ 0 }; }
void Mutex_Destroy(Mutex *mutex) { delete mutex; }
bool Mutex_Lock(Mutex *mutex) { mutex->locked++; return true; }
bool Mutex_Unlock(Mutex *mutex) { mutex->locked--; return true; }
Cond *Cond_Create(void) { return new Cond{ 0 }; }
void Cond_Destroy(Cond *cond) { delete cond; }
bool Cond_Signal(Cond *cond) { (void)cond; return true; }
bool Cond_Wait(Cond *cond, Mutex *mutex) { (void)cond; (void)mutex; return true; }
bool Cond_TimedWait(Cond *cond, Mutex *mutex, unsigned ms) { (void)cond; (void)mutex; (void)ms; return false; }
Sem *Sem_Create(void) { return new Sem{ 0 }; }
void Sem_Destroy(Sem *sem) { delete sem; }
bool Sem_Wait(Sem *sem) { if (sem->count > 0) sem->count--; return true; }
bool Sem_TimedWait(Sem *sem, unsigned ms) { (void)ms; if (sem->count > 0) { sem->count--; return true; } return false; }
bool Sem_Post(Sem *sem) { sem->count++; return true; }
} }

extern "C" {
void *__cxa_allocate_exception(size_t size) { (void)size; std::abort(); }
void __cxa_throw(void *obj, void *tinfo, void (*dest)(void *)) { (void)obj; (void)tinfo; (void)dest; std::abort(); }
}
