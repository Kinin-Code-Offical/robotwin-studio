/* The bouncing ball of ball.c as an FMI 3.0 model-exchange FMU, written for RobotWin's tests: the importer integrates
   h' = v, v' = -g; the event indicator h finds the floor (v becomes -e v there), a time event every `tick` seconds
   counts ticks, and every completed integrator step is counted (it asks for them: needsCompletedIntegratorStep).
   Variables (value references): 0 h, 1 der(h), 2 v, 3 der(v), 4 g, 5 e, 8 tick (Float64 parameters), 6 bounces,
   7 ticks, 9 completed (Int32 outputs), 10 z (the event indicator). */
#include <math.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <stdbool.h>
#include <stdint.h>

typedef void *fmi3Instance;
typedef void *fmi3InstanceEnvironment;
typedef unsigned int fmi3ValueReference;
typedef double fmi3Float64;
typedef int32_t fmi3Int32;
typedef bool fmi3Boolean;
typedef const char *fmi3String;
typedef enum { fmi3OK, fmi3Warning, fmi3Discard, fmi3Error, fmi3Fatal } fmi3Status;
typedef void (*fmi3LogMessageCallback)(fmi3InstanceEnvironment, fmi3Status, fmi3String, fmi3String);

#define EXPORT __declspec(dllexport)
#define TOKEN "{9d4c2e71-0b3a-4f5e-8c21-ball3}"

typedef struct
{
    double time, h, v, g, e, tick;
    int bounces, ticks, completed;
} Model;

EXPORT fmi3Instance fmi3InstantiateModelExchange(fmi3String name, fmi3String token, fmi3String resources, fmi3Boolean visible,
    fmi3Boolean logging, fmi3InstanceEnvironment env, fmi3LogMessageCallback log)
{
    Model *m;
    if (token == NULL || strcmp(token, TOKEN) != 0) return NULL;
    m = (Model *)calloc(1, sizeof(Model));
    if (m == NULL) return NULL;
    m->h = 1;
    m->g = 9.81;
    m->e = 0.7;
    m->tick = 0.25;
    if (log != NULL) log(env, fmi3OK, "info", "ball3 ready");
    return m;
}

EXPORT void fmi3FreeInstance(fmi3Instance c) { free(c); }

EXPORT fmi3Status fmi3EnterInitializationMode(fmi3Instance c, fmi3Boolean td, fmi3Float64 tol, fmi3Float64 start, fmi3Boolean sd, fmi3Float64 stop)
{
    ((Model *)c)->time = start;
    return fmi3OK;
}
EXPORT fmi3Status fmi3ExitInitializationMode(fmi3Instance c) { return fmi3OK; }
EXPORT fmi3Status fmi3Terminate(fmi3Instance c) { return fmi3OK; }

EXPORT fmi3Status fmi3SetFloat64(fmi3Instance c, const fmi3ValueReference vr[], size_t nvr, const fmi3Float64 v[], size_t nv)
{
    Model *m = (Model *)c;
    size_t i;
    for (i = 0; i < nvr; i++)
    {
        switch (vr[i])
        {
            case 0: m->h = v[i]; break;
            case 2: m->v = v[i]; break;
            case 4: m->g = v[i]; break;
            case 5: m->e = v[i]; break;
            case 8: m->tick = v[i]; break;
            default: return fmi3Error;
        }
    }
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetFloat64(fmi3Instance c, const fmi3ValueReference vr[], size_t nvr, fmi3Float64 v[], size_t nv)
{
    Model *m = (Model *)c;
    size_t i;
    for (i = 0; i < nvr; i++)
    {
        switch (vr[i])
        {
            case 0: v[i] = m->h; break;
            case 1: v[i] = m->v; break;
            case 2: v[i] = m->v; break;
            case 3: v[i] = -m->g; break;
            case 4: v[i] = m->g; break;
            case 5: v[i] = m->e; break;
            case 8: v[i] = m->tick; break;
            case 10: v[i] = m->h; break;
            default: return fmi3Error;
        }
    }
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetInt32(fmi3Instance c, const fmi3ValueReference vr[], size_t nvr, fmi3Int32 v[], size_t nv)
{
    Model *m = (Model *)c;
    size_t i;
    for (i = 0; i < nvr; i++)
    {
        if (vr[i] == 6) v[i] = m->bounces;
        else if (vr[i] == 7) v[i] = m->ticks;
        else if (vr[i] == 9) v[i] = m->completed;
        else return fmi3Error;
    }
    return fmi3OK;
}

EXPORT fmi3Status fmi3SetTime(fmi3Instance c, fmi3Float64 t)
{
    ((Model *)c)->time = t;
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetNumberOfContinuousStates(fmi3Instance c, size_t *n)
{
    *n = 2;
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetNumberOfEventIndicators(fmi3Instance c, size_t *n)
{
    *n = 1;
    return fmi3OK;
}

EXPORT fmi3Status fmi3SetContinuousStates(fmi3Instance c, const fmi3Float64 x[], size_t nx)
{
    Model *m = (Model *)c;
    if (nx != 2) return fmi3Error;
    m->h = x[0];
    m->v = x[1];
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetContinuousStates(fmi3Instance c, fmi3Float64 x[], size_t nx)
{
    Model *m = (Model *)c;
    if (nx != 2) return fmi3Error;
    x[0] = m->h;
    x[1] = m->v;
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetNominalsOfContinuousStates(fmi3Instance c, fmi3Float64 x[], size_t nx)
{
    if (nx != 2) return fmi3Error;
    x[0] = 1;
    x[1] = 1;
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetContinuousStateDerivatives(fmi3Instance c, fmi3Float64 dx[], size_t nx)
{
    Model *m = (Model *)c;
    if (nx != 2) return fmi3Error;
    dx[0] = m->v;
    dx[1] = -m->g;
    return fmi3OK;
}

EXPORT fmi3Status fmi3GetEventIndicators(fmi3Instance c, fmi3Float64 z[], size_t nz)
{
    Model *m = (Model *)c;
    if (nz != 1) return fmi3Error;
    z[0] = m->h;
    return fmi3OK;
}

EXPORT fmi3Status fmi3EnterEventMode(fmi3Instance c) { return fmi3OK; }
EXPORT fmi3Status fmi3EnterContinuousTimeMode(fmi3Instance c) { return fmi3OK; }

EXPORT fmi3Status fmi3UpdateDiscreteStates(fmi3Instance c, fmi3Boolean *needUpdate, fmi3Boolean *terminate, fmi3Boolean *nominalsChanged,
    fmi3Boolean *valuesChanged, fmi3Boolean *nextDefined, fmi3Float64 *nextTime)
{
    Model *m = (Model *)c;
    double next;
    *needUpdate = false;
    *terminate = false;
    *nominalsChanged = false;
    *valuesChanged = false;
    if (m->h <= 0 && m->v < 0)   /* the floor: bounce */
    {
        m->h = 0;
        m->v = -m->e * m->v;
        m->bounces++;
        *valuesChanged = true;
    }
    next = (m->ticks + 1) * m->tick;
    if (m->tick > 0 && m->time >= next - 1e-9)
    {
        m->ticks++;
        next = (m->ticks + 1) * m->tick;
    }
    *nextDefined = m->tick > 0;
    *nextTime = next;
    return fmi3OK;
}

EXPORT fmi3Status fmi3CompletedIntegratorStep(fmi3Instance c, fmi3Boolean noSetPrior, fmi3Boolean *enterEventMode, fmi3Boolean *terminate)
{
    ((Model *)c)->completed++;
    *enterEventMode = false;
    *terminate = false;
    return fmi3OK;
}
