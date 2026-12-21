# The garbage collector for guests, sevmgc.
if(NOT DOTNET_EXECUTABLE)
  return()
endif()
set(SEVM_MODULES ${CMAKE_BINARY_DIR}/tools/modules CACHE INTERNAL "Directory with sevmgc.sevm")
file(MAKE_DIRECTORY ${SEVM_MODULES})
set(sevmgc ${SEVM_MODULES}/sevmgc.sevm)
sevm_cil(sevmgc ${sevmgc} ${CMAKE_SOURCE_DIR}/src/tools/sevmgc/sevmgc.csproj)
sevm_c_test(gc_test_collector test_collector.c)
add_test(NAME gc-collector COMMAND gc_test_collector ${sevmgc})

# Prints times; run it by hand.
sevm_cil(gc_bench ${CMAKE_CURRENT_BINARY_DIR}/gc_bench.sevm ${CMAKE_CURRENT_SOURCE_DIR}/bench/gc-bench.csproj)
sevm_cil_again(gc_bench_gc ${CMAKE_CURRENT_BINARY_DIR}/gc_bench_gc.sevm gc_bench OPTIONS --gc)
