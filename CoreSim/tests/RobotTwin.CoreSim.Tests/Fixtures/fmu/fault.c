/* An FMI 2.0 co-simulation FMU that misbehaves as its parameter "mode" asks, written for RobotWin's tests: y = k ref + K.
   0 nothing, 1 prints a line each step, 2 prints with no line's end, 3 logs 5 messages a step, and from 20 ms on: 4 gives an
   output that is no number, 5 answers a step with fmi2Error, 6 with fmi2Fatal; 7 refuses to leave initialisation.
   Variables: 0 ref (input), 1 y (output), 2 mode, 3 k, 4 K (parameters). */
#include <math.h>
#include <stdio.h>
#include <stddef.h>
#include <string.h>

typedef void *fmi2Component;
typedef void *fmi2ComponentEnvironment;
typedef unsigned int fmi2ValueReference;
typedef double fmi2Real;
typedef int fmi2Integer;
typedef int fmi2Boolean;
typedef const char *fmi2String;
typedef enum { fmi2OK, fmi2Warning, fmi2Discard, fmi2Error, fmi2Fatal, fmi2Pending } fmi2Status;
typedef void (*fmi2CallbackLogger)(fmi2ComponentEnvironment, fmi2String, fmi2Status, fmi2String, fmi2String, ...);
typedef void *(*fmi2CallbackAllocateMemory)(size_t, size_t);
typedef void (*fmi2CallbackFreeMemory)(void *);
typedef struct
{
    fmi2CallbackLogger logger;
    fmi2CallbackAllocateMemory allocateMemory;
    fmi2CallbackFreeMemory freeMemory;
    void *stepFinished;
    fmi2ComponentEnvironment componentEnvironment;
} fmi2CallbackFunctions;

#define EXPORT __declspec(dllexport)
#define GUID "{8c4e810f-3df3-4a00-8276-176fa3c9f0fa}"

typedef struct
{
    double ref, y, mode, k, big;
    fmi2Status worst;
    const fmi2CallbackFunctions *cb;
} Model;

EXPORT fmi2Component fmi2Instantiate(fmi2String name, int type, fmi2String guid, fmi2String resources,
                                     const fmi2CallbackFunctions *f, fmi2Boolean visible, fmi2Boolean logging)
{
    Model *m;
    if (type != 1 || guid == NULL || strcmp(guid, GUID) != 0) return NULL;
    m = (Model *)f->allocateMemory(1, sizeof(Model));
    if (m == NULL) return NULL;
    m->k = 1;
    m->cb = f;
    return m;
}

EXPORT fmi2Status fmi2SetupExperiment(fmi2Component c, fmi2Boolean td, fmi2Real tol, fmi2Real start, fmi2Boolean sd, fmi2Real stop) { return fmi2OK; }
EXPORT fmi2Status fmi2EnterInitializationMode(fmi2Component c) { return fmi2OK; }
EXPORT fmi2Status fmi2ExitInitializationMode(fmi2Component c)
{
    Model *m = (Model *)c;
    m->y = m->k * m->ref + m->big;
    return m->mode == 7 ? fmi2Error : fmi2OK;
}


/* what the standard forbids after an error ends the process, as it may in a real one */
static void Allowed(Model *m, int upTo)
{
    if (m->worst > upTo) { volatile int *nowhere = 0; *nowhere = 1; }
}

EXPORT fmi2Status fmi2Terminate(fmi2Component c)
{
    Allowed((Model *)c, 2);
    return fmi2OK;
}


EXPORT void fmi2FreeInstance(fmi2Component c)
{
    Model *m = (Model *)c;
    if (m == NULL) return;
    Allowed(m, 3);
    m->cb->freeMemory(m);
}

EXPORT fmi2Status fmi2SetReal(fmi2Component c, const fmi2ValueReference vr[], size_t n, const fmi2Real v[])
{
    Model *m = (Model *)c;
    size_t i;
    for (i = 0; i < n; i++)
    {
        switch (vr[i])
        {
            case 0: m->ref = v[i]; break;
            case 2: m->mode = v[i]; break;
            case 3: m->k = v[i]; break;
            case 4: m->big = v[i]; break;
            default: return fmi2Error;
        }
    }

    return fmi2OK;
}

EXPORT fmi2Status fmi2GetReal(fmi2Component c, const fmi2ValueReference vr[], size_t n, fmi2Real v[])
{
    Model *m = (Model *)c;
    size_t i;
    for (i = 0; i < n; i++)
    {
        switch (vr[i])
        {
            case 0: v[i] = m->ref; break;
            case 1: v[i] = m->y; break;
            case 2: v[i] = m->mode; break;
            case 3: v[i] = m->k; break;
            case 4: v[i] = m->big; break;
            default: return fmi2Error;
        }
    }

    return fmi2OK;
}

EXPORT fmi2Status fmi2SetInteger(fmi2Component c, const fmi2ValueReference vr[], size_t n, const fmi2Integer v[]) { return n == 0 ? fmi2OK : fmi2Error; }

EXPORT fmi2Status fmi2GetInteger(fmi2Component c, const fmi2ValueReference vr[], size_t n, fmi2Integer v[]) { return n == 0 ? fmi2OK : fmi2Error; }

EXPORT fmi2Status fmi2SetBoolean(fmi2Component c, const fmi2ValueReference vr[], size_t n, const fmi2Boolean v[]) { return n == 0 ? fmi2OK : fmi2Error; }

EXPORT fmi2Status fmi2GetBoolean(fmi2Component c, const fmi2ValueReference vr[], size_t n, fmi2Boolean v[]) { return n == 0 ? fmi2OK : fmi2Error; }

EXPORT fmi2Status fmi2DoStep(fmi2Component c, fmi2Real t, fmi2Real h, fmi2Boolean noSetPrior)
{
    Model *m = (Model *)c;
    int i, mode = (int)m->mode;
    m->y = m->k * m->ref + m->big;
    if (mode == 1) { printf("at %g s\n", t); fflush(stdout); }
    if (mode == 2) { printf("at %g s; ", t); fflush(stdout); }
    if (mode == 3) for (i = 0; i < 5; i++) m->cb->logger(m->cb->componentEnvironment, "fault", fmi2OK, "info", t > 0.0985 ? "the last step" : "a step");
    if (t < 0.0205) return fmi2OK;
    if (mode == 4) m->y = sqrt(-1.0 - m->ref * m->ref);
    if (mode == 5) return m->worst = fmi2Error;
    if (mode == 6) return m->worst = fmi2Fatal;
    return fmi2OK;
}
