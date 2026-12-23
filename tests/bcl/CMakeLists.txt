if(NOT TARGET sevm_bcl)
  return()
endif()
sevm_c_test(bcl_test_host test_bcl.c)
target_link_libraries(bcl_test_host PRIVATE sevm_bcl_static)
target_include_directories(bcl_test_host PRIVATE ${CMAKE_SOURCE_DIR}/src/tools/sevm-urt)
add_test(NAME bcl-host COMMAND ${CMAKE_COMMAND} -DTEST=$<TARGET_FILE:bcl_test_host>
  -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/host -P ${CMAKE_SOURCE_DIR}/tests/urt/run_test.cmake)

if(NOT TARGET sevm-urt OR NOT DOTNET_EXECUTABLE)
  return()
endif()
# One program, with the files of sevm-urt and of other hosts.
set(guest ${CMAKE_CURRENT_BINARY_DIR}/guest.sevm)
sevm_cil(bcl_guest ${guest} ${CMAKE_CURRENT_SOURCE_DIR}/guest/bcl-guest.csproj)
function(bcl_guest_test name host)
  add_test(NAME bcl-guest-${name} COMMAND ${CMAKE_COMMAND} -DURT=${host} ${ARGN} -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/guest/Program.cs
    -DPROGRAM=${guest} -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/guest_${name} -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
endfunction()
bcl_guest_test(urt $<TARGET_FILE:sevm-urt>)
