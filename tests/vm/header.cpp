/* Compile check: sevm.h must be usable from C++11. */
#include "sevm.h"
int sevm_header_compiles_as_cpp() { return SEVM_GetAbiVersion() == SEVM_ABI_VERSION; }
