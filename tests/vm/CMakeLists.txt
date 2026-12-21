foreach(t api memory loader math interp modules limits threads)
  sevm_c_test(test_vm_${t} test_${t}.c)
  add_test(NAME vm-${t} COMMAND test_vm_${t})
endforeach()

add_library(test_vm_header_cpp OBJECT header.cpp)
target_link_libraries(test_vm_header_cpp PRIVATE sevm_static sevm_options)
set_target_properties(test_vm_header_cpp PROPERTIES CXX_STANDARD 11)

sevm_c_test(bench_vm bench/bench.c)

file(GLOB corpus CONFIGURE_DEPENDS ${CMAKE_CURRENT_SOURCE_DIR}/fuzz/corpus/*)
sevm_c_test(fuzz_vm_replay fuzz/fuzz_vm.c)
target_compile_definitions(fuzz_vm_replay PRIVATE SEVM_FUZZ_REPLAY)
add_test(NAME vm-fuzz-corpus COMMAND fuzz_vm_replay ${corpus})
if(SEVM_FUZZ)
  sevm_c_test(fuzz_vm fuzz/fuzz_vm.c)
  target_link_options(fuzz_vm PRIVATE -fsanitize=fuzzer)
endif()
