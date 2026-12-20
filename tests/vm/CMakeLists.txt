foreach(t api memory loader math interp modules limits)
  sevm_c_test(test_vm_${t} test_${t}.c)
  add_test(NAME vm-${t} COMMAND test_vm_${t})
endforeach()

add_library(test_vm_header_cpp OBJECT header.cpp)
target_link_libraries(test_vm_header_cpp PRIVATE sevm_static sevm_options)
set_target_properties(test_vm_header_cpp PROPERTIES CXX_STANDARD 11)
