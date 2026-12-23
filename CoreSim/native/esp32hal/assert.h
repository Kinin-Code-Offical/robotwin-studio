/* [olum-dili] The chip's assert(): it says where and what on the serial port and restarts the chip (a PANIC restart); the C
   library's own ended the whole process, or asked in a window. No include guard: NDEBUG may change between includes. */
#ifdef __cplusplus
extern "C" void rw_assert_failed(const char* file, int line, const char* function, const char* expression);
#else
void rw_assert_failed(const char* file, int line, const char* function, const char* expression);
#if !defined(static_assert) && (!defined(__STDC_VERSION__) || __STDC_VERSION__ < 202311L)
#define static_assert _Static_assert
#endif
#endif

#undef assert
#ifdef NDEBUG
#define assert(x) ((void)0)
#else
#define assert(x) ((x) ? (void)0 : rw_assert_failed(__FILE__, __LINE__, __FUNCTION__, #x))
#endif
