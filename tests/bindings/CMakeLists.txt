# The C ABI and the bindings.
sevm_c_test(bindings_abi test_abi.c)
add_test(NAME bindings-abi COMMAND bindings_abi)
if(WIN32)
  set(tool ${CMAKE_LINKER})
else()
  set(tool ${CMAKE_NM})
endif()
add_test(NAME bindings-exports COMMAND ${CMAKE_COMMAND} -DLIBRARY=$<TARGET_FILE:sevm> -DTOOL=${tool} -DWINDOWS=${WIN32}
  -P ${CMAKE_CURRENT_SOURCE_DIR}/exports.cmake)
