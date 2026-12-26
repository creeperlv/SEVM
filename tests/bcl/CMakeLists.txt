if(NOT TARGET sevm_bcl)
  return()
endif()
sevm_c_test(bcl_test_host test_bcl.c)
target_link_libraries(bcl_test_host PRIVATE sevm_bcl_static)
target_include_directories(bcl_test_host PRIVATE ${CMAKE_SOURCE_DIR}/src/tools/sevm-urt)
add_test(NAME bcl-host COMMAND ${CMAKE_COMMAND} -DTEST=$<TARGET_FILE:bcl_test_host>
  -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/host -P ${CMAKE_SOURCE_DIR}/tests/urt/run_test.cmake)
add_test(NAME bcl-exports COMMAND ${CMAKE_COMMAND} -DLIBRARY=$<TARGET_FILE:sevm_bcl> -DTOOL=$<IF:$<BOOL:${WIN32}>,${CMAKE_LINKER},${CMAKE_NM}>
  -DWINDOWS=${WIN32} -DLIST=${CMAKE_CURRENT_SOURCE_DIR}/exports.txt -P ${CMAKE_SOURCE_DIR}/tests/bindings/exports.cmake)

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

sevm_c_test(bcl_cpp test_bcl_cpp.cpp)
target_link_libraries(bcl_cpp PRIVATE sevm_cpp sevm_bcl_static)
add_test(NAME bcl-cpp COMMAND bcl_cpp ${guest})
bcl_guest_test(cpp $<TARGET_FILE:bcl_cpp> -DNO_OPTIONS=1)

# Tasks in a host without threads, and with emulated ones. tests/cil runs the program with threads of the system.
set(tasks ${CMAKE_BINARY_DIR}/tests/cil)
foreach(threads alone emulated)
  add_test(NAME bcl-tasks-${threads} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:bcl_cpp> -DNO_OPTIONS=1 -DMORE_ARGS=${threads}
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/../cil/tasks/Program.cs -DPROGRAM=${tasks}/tasks.sevm
    -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/tasks_${threads} -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
  if(NOT SEVM_GC)
    continue()
  endif()
  add_test(NAME bcl-tasks-${threads}-gc COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:bcl_cpp> -DNO_OPTIONS=1 -DMORE_ARGS=${threads}
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/../cil/tasks/Program.cs -DPROGRAM=${tasks}/gc/tasks.sevm
    -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/tasks_${threads}_gc -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
endforeach()
