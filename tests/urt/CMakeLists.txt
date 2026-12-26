if(NOT TARGET sevm-urt)
  return()
endif()
set(std ${CMAKE_SOURCE_DIR}/src/tools/sevm-urt/guest/std.sevmasm)

if(SEVM_URT_FFI)
  add_library(urt_testlib SHARED ffi/testlib.c)
  target_link_libraries(urt_testlib PRIVATE sevm_options Threads::Threads)
  set(testlib $<TARGET_FILE:urt_testlib>)
endif()

if(DOTNET_EXECUTABLE)
  # Programs in SEVM assembly, and the samples; run.cmake describes their comments.
  file(GLOB programs CONFIGURE_DEPENDS programs/*.sevmasm ${CMAKE_SOURCE_DIR}/samples/asm/*.sevmasm)
  if(NOT SEVM_URT_FFI)
    list(FILTER programs EXCLUDE REGEX "/ffi_[a-z_]*\\.sevmasm$")
  endif()
  set(outputs "")
  foreach(source IN LISTS programs)
    get_filename_component(name ${source} NAME_WE)
    set(output ${CMAKE_CURRENT_BINARY_DIR}/${name}.sevm)
    sevm_assemble(${output} SOURCES ${source} ${std})
    list(APPEND outputs ${output})
    add_test(NAME urt-${name} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${source}
      -DPROGRAM=${output} -DLIB=${testlib} -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/${name} -P ${CMAKE_CURRENT_SOURCE_DIR}/run.cmake)
    set_tests_properties(urt-${name} PROPERTIES SKIP_REGULAR_EXPRESSION "^SKIPPED")
  endforeach()
  # The same with emulated threads. The others wait for files or sockets, which holds up all threads.
  set(emulated threads sync thread_trap)
  if(NOT SEVM_SCHEDULER)
    set(emulated)
  endif()
  foreach(name ${emulated})
    add_test(NAME urt-emulated-${name} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DEXTRA=--emulate-threads
      -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/programs/${name}.sevmasm -DPROGRAM=${CMAKE_CURRENT_BINARY_DIR}/${name}.sevm
      -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/emulated_${name} -P ${CMAKE_CURRENT_SOURCE_DIR}/run.cmake)
  endforeach()
  add_test(NAME urt-emulated-ffi COMMAND sevm-urt --emulate-threads --allow-ffi program.sevm)
  set_tests_properties(urt-emulated-ffi PROPERTIES PASS_REGULAR_EXPRESSION "sevm-urt: --allow-ffi cannot be used")
  file(MAKE_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR}/libs)
  sevm_assemble(${CMAKE_CURRENT_BINARY_DIR}/libs/triple.sevm SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/libs/triple.sevmasm)
  list(APPEND outputs ${CMAKE_CURRENT_BINARY_DIR}/libs/triple.sevm)
  add_test(NAME urt-no-program COMMAND sevm-urt does-not-exist.sevm)
  add_test(NAME urt-bad-option COMMAND sevm-urt --what)
  set_tests_properties(urt-no-program urt-bad-option PROPERTIES PASS_REGULAR_EXPRESSION "sevm-urt: ")
  # Restrictions of files that cannot be meant.
  foreach(case "ffi|--allow-ffi|--memory|/tmp" "mount|--mount|/data" "twice|--memory|/a|--memory|/a" "relative|--memory|a"
      "directory|--root|does-not-exist" "value|--root")
    string(REPLACE "|" ";" case "${case}")
    list(POP_FRONT case test)
    add_test(NAME urt-bad-files-${test} COMMAND sevm-urt ${case} program.sevm)
    set_tests_properties(urt-bad-files-${test} PROPERTIES PASS_REGULAR_EXPRESSION "sevm-urt: [^\n]*--")
  endforeach()
  add_test(NAME urt-sevm-path COMMAND ${CMAKE_COMMAND} -E env SEVM_PATH=${CMAKE_CURRENT_BINARY_DIR}/libs
    ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/programs/library.sevmasm
    -DPROGRAM=${CMAKE_CURRENT_BINARY_DIR}/library.sevm -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/sevm_path -DNO_OPTIONS=1
    -P ${CMAKE_CURRENT_SOURCE_DIR}/run.cmake)
  add_custom_target(urt_programs ALL DEPENDS ${outputs})
endif()

# Every syscall, called by guest code inside of a C test.
function(sevm_urt_test name)
  sevm_c_test(urt_test_${name} test_${name}.c)
  target_link_libraries(urt_test_${name} PRIVATE sevm_urt_core)
  set(dir ${CMAKE_CURRENT_BINARY_DIR}/run/test_${name})
  add_test(NAME urt-test-${name} COMMAND ${CMAKE_COMMAND} -DTEST=$<TARGET_FILE:urt_test_${name}> -DDIR=${dir}
    -DURT=$<TARGET_FILE:sevm-urt> -P ${CMAKE_CURRENT_SOURCE_DIR}/run_test.cmake)
endfunction()
foreach(test errors files system net tls)
  sevm_urt_test(${test})
endforeach()
if(SEVM_URT_FFI)
  sevm_urt_test(ffi)
  set_property(TEST urt-test-ffi PROPERTY ENVIRONMENT TESTLIB=$<TARGET_FILE:urt_testlib>)
endif()
