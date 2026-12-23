if(NOT TARGET sevm_bcl)
  return()
endif()
sevm_c_test(bcl_test_host test_bcl.c)
target_link_libraries(bcl_test_host PRIVATE sevm_bcl_static)
target_include_directories(bcl_test_host PRIVATE ${CMAKE_SOURCE_DIR}/src/tools/sevm-urt)
add_test(NAME bcl-host COMMAND ${CMAKE_COMMAND} -DTEST=$<TARGET_FILE:bcl_test_host>
  -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/host -P ${CMAKE_SOURCE_DIR}/tests/urt/run_test.cmake)
