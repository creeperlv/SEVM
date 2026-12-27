# Programs in C#, translated by sevmciltc.
if(NOT TARGET sevm-urt OR NOT DOTNET_EXECUTABLE)
  return()
endif()
set(out ${CMAKE_CURRENT_BINARY_DIR})
set(run ${CMAKE_CURRENT_SOURCE_DIR}/../urt/run.cmake)

sevm_cil(hosted ${out}/hosted.sevm ${CMAKE_CURRENT_SOURCE_DIR}/hosted/cil-hosted.csproj)
sevm_c_test(cil_test_hosted test_hosted.c)
add_test(NAME cil-hosted COMMAND cil_test_hosted ${out}/hosted.sevm)
sevm_cil(hosted_stripped ${out}/hosted_stripped.sevm ${CMAKE_CURRENT_SOURCE_DIR}/hosted/cil-hosted.csproj OPTIONS --strip-locals)
add_test(NAME cil-hosted-stripped COMMAND cil_test_hosted ${out}/hosted_stripped.sevm)

function(run_program name)
  cmake_parse_arguments(R "" "SOURCE;PROJECT" "" ${ARGN})
  sevm_cil(${name} ${out}/${name}.sevm ${R_PROJECT})
  add_test(NAME cil-${name} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${R_SOURCE}
    -DPROGRAM=${out}/${name}.sevm -DDIR=${out}/run/${name} -P ${run})
endfunction()

file(MAKE_DIRECTORY ${out}/libs)
sevm_cil(library ${out}/libs/library.sevm ${CMAKE_CURRENT_SOURCE_DIR}/library/cil-library.csproj OPTIONS --name library)
sevm_assemble(${out}/libs/bridge.sevm SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/bridge.sevmasm)
sevm_assemble(${out}/libs/triple.sevm SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/../urt/libs/triple.sevmasm)
add_custom_target(cil_libraries ALL DEPENDS ${out}/libs/bridge.sevm ${out}/libs/triple.sevm)
foreach(name system threads locks tasks tls imports)
  run_program(${name} SOURCE ${CMAKE_CURRENT_SOURCE_DIR}/${name}/Program.cs PROJECT ${CMAKE_CURRENT_SOURCE_DIR}/${name}/cil-${name}.csproj)
endforeach()

sevm_cil_again(locks_ignored ${out}/locks_ignored.sevm locks OPTIONS --lock-without-threads ignore)
sevm_c_test(cil_test_locks test_locks.c)
add_test(NAME cil-locks-emulated COMMAND cil_test_locks ${out}/locks.sevm ${out}/locks_ignored.sevm ${out}/tasks.sevm)

set(samples hello wordcount primes)
if(SEVM_URT_FFI)
  list(APPEND samples native)
endif()
foreach(name IN LISTS samples)
  set(dir ${CMAKE_SOURCE_DIR}/samples/csharp/${name})
  run_program(sample_${name} SOURCE ${dir}/Program.cs PROJECT ${dir}/${name}.csproj)
endforeach()

# The same source on .NET and on SEVM, optimised and not.
sevm_dotnet_tool(cil_differential_net ${CMAKE_CURRENT_SOURCE_DIR}/differential/net/differential-net.csproj differential-net.dll
  SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/differential/source)
# TLS, with servers in another program
sevm_dotnet_tool(cil_tls_server ${CMAKE_CURRENT_SOURCE_DIR}/tls_server/tls-server.csproj tls-server.dll)
set(secure -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL} -DSERVER=${cil_tls_server_DLL})
foreach(config Release Debug)
  sevm_cil(differential_${config} ${out}/differential_${config}.sevm ${CMAKE_CURRENT_SOURCE_DIR}/differential/sevm/differential.csproj
    CONFIG ${config} SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/differential/source)
  add_test(NAME cil-differential-${config} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL}
    -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${out}/differential_${config}.sevm -DDIR=${out}/run/differential_${config}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
  # Sockets and HTTP
  add_test(NAME cil-network-${config} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL}
    -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${out}/differential_${config}.sevm -DARGS=network -DDIR=${out}/run/network_${config}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
  add_test(NAME cil-secure-${config} COMMAND ${CMAKE_COMMAND} ${secure} -DURT=$<TARGET_FILE:sevm-urt>
    -DSEVM=${out}/differential_${config}.sevm "-DARGS=secure|@ports@|@ca@" -DDIR=${out}/run/secure_${config}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
endforeach()
add_test(NAME cil-differential-emulated COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL}
  -DURT=$<TARGET_FILE:sevm-urt> -DEXTRA=--emulate-threads -DSEVM=${out}/differential_Release.sevm -DDIR=${out}/run/differential_emulated
  -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
# The same in a host of its own, without threads and with emulated ones
foreach(threads alone emulated)
  add_test(NAME cil-network-${threads} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL}
    -DURT=$<TARGET_FILE:bcl_cpp> -DSEVM=${out}/differential_Release.sevm "-DARGS=network|${threads}"
    -DDIR=${out}/run/network_${threads} -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
  add_test(NAME cil-secure-${threads} COMMAND ${CMAKE_COMMAND} ${secure} -DURT=$<TARGET_FILE:bcl_cpp>
    -DSEVM=${out}/differential_Release.sevm "-DARGS=secure|@ports@|@ca@|${threads}" -DDIR=${out}/run/secure_${threads}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
endforeach()

# The translation as a part of dotnet build.
add_test(NAME cil-msbuild COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DROOT=${CMAKE_SOURCE_DIR}
  -DURT=$<TARGET_FILE:sevm-urt> -DSEVMASM=${sevmasm_DLL} -DDIR=${out}/msbuild -DGC=${SEVM_GC} -P ${CMAKE_CURRENT_SOURCE_DIR}/msbuild.cmake)

# The same with the package Sevm.Sdk, in projects that know nothing of this repository.
add_test(NAME cil-sdk-package COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DROOT=${CMAKE_SOURCE_DIR}
  -DURT=$<TARGET_FILE:sevm-urt> -DDIR=${out}/sdk -DGC=${SEVM_GC} -P ${CMAKE_CURRENT_SOURCE_DIR}/sdk.cmake)
set_tests_properties(cil-msbuild cil-sdk-package PROPERTIES RESOURCE_LOCK sevmciltc) # both build it

# Errors end the program with a message. Each line: argument, then a part of the message.
sevm_cil(panics ${out}/panics.sevm ${CMAKE_CURRENT_SOURCE_DIR}/panics/cil-panics.csproj)
foreach(case
    "index|System.IndexOutOfRangeException" "negative|System.IndexOutOfRangeException" "store|System.IndexOutOfRangeException"
    "long|System.IndexOutOfRangeException" "char|System.IndexOutOfRangeException" "address|System.IndexOutOfRangeException"
    "nullfield|null" "nullcall|null" "nullvirtual|null" "nullstring|null" "nullarray|null" "divide|division by zero"
    "parse|System.FormatException" "overflow|System.OverflowException" "parsenull|System.ArgumentNullException"
    "substring|System.ArgumentOutOfRangeException.*length" "missing|System.IO.FileNotFoundException.*does-not-exist"
    "size|System.OverflowException" "memory|System.OutOfMemoryException" "abs|System.OverflowException"
    "cast|InvalidCastException.*'Cat' to type 'Dog'" "castinterface|InvalidCastException.*'Dog' to type 'ICat'"
    "caststring|InvalidCastException.*'System.Int32\\[\\]' to type 'System.String'" "castarray|InvalidCastException.*'System.String' to"
    "unbox|InvalidCastException.*'System.Int32' to type 'System.Int64'" "unboxnull|System.NullReferenceException" "nullinterface|null"
    "compare|System.ArgumentException"
    "thrown|Unhandled exception. OwnException: own 1" "notcaught|Unhandled exception. OwnException: own 2" "again|Unhandled exception. OwnException: own 3"
    "replaced|InvalidOperationException: outer.* ---> System.NullReferenceException: Object" "thread|Unhandled exception. OwnException: own 4"
    "finally|the block runs.*Unhandled exception. OwnException: own 5" "failfast|own message" "recursion|stack overflow")
  string(REPLACE "|" ";" case "${case}")
  list(GET case 0 argument)
  list(GET case 1 message)
  add_test(NAME cil-panic-${argument} COMMAND sevm-urt ${out}/panics.sevm ${argument})
  set_tests_properties(cil-panic-${argument} PROPERTIES PASS_REGULAR_EXPRESSION "${message}")
  # The same text for a `catch`, except for what no program can catch.
  if(NOT argument MATCHES "^(thread|failfast|recursion|finally)$")
    string(REGEX REPLACE "^Unhandled exception. " "" message "${message}")
    string(REGEX REPLACE "^null$" "System.NullReferenceException: Object" message "${message}")
    string(REPLACE "division by zero" "System.DivideByZeroException" message "${message}")
    add_test(NAME cil-caught-${argument} COMMAND sevm-urt ${out}/panics.sevm caught ${argument})
    set_tests_properties(cil-caught-${argument} PROPERTIES PASS_REGULAR_EXPRESSION "caught [^\n]*${message}"
      FAIL_REGULAR_EXPRESSION "Unhandled")
  endif()
endforeach()

if(SEVM_URT_FFI)
  run_program(ffi SOURCE ${CMAKE_CURRENT_SOURCE_DIR}/ffi/Program.cs PROJECT ${CMAKE_CURRENT_SOURCE_DIR}/ffi/cil-ffi.csproj)
  sevm_cil(ffi_missing ${out}/ffi_missing.sevm ${CMAKE_CURRENT_SOURCE_DIR}/ffi_missing/cil-ffi_missing.csproj)
  add_test(NAME cil-ffi-no-library COMMAND sevm-urt --allow-ffi ${out}/ffi_missing.sevm library)
  add_test(NAME cil-ffi-no-function COMMAND sevm-urt --allow-ffi ${out}/ffi_missing.sevm function)
  set_tests_properties(cil-ffi-no-library PROPERTIES PASS_REGULAR_EXPRESSION "DllNotFoundException.*no-such-library")
  set_tests_properties(cil-ffi-no-function PROPERTIES PASS_REGULAR_EXPRESSION "EntryPointNotFoundException.*no_such_function")
  foreach(test cil-ffi cil-ffi-no-function)
    set_property(TEST ${test} PROPERTY ENVIRONMENT_MODIFICATION
      "DYLD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;LD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>")
  endforeach()
endif()

# The same programs with the garbage collector: collections as usual, and at every allocation.
if(NOT SEVM_GC)
  return()
endif()
foreach(mode gc gc-stress)
  set(options --gc)
  if(mode MATCHES stress)
    list(APPEND options --gc-stress)
  endif()
  set(dir ${out}/${mode})
  file(MAKE_DIRECTORY ${dir}/libs)
  sevm_cil_again(library_${mode} ${dir}/libs/library.sevm library OPTIONS --name library ${options})
  add_custom_command(OUTPUT ${dir}/libs/bridge.sevm ${dir}/libs/triple.sevm
    COMMAND ${CMAKE_COMMAND} -E copy ${out}/libs/bridge.sevm ${out}/libs/triple.sevm ${dir}/libs
    DEPENDS cil_libraries ${out}/libs/bridge.sevm ${out}/libs/triple.sevm)
  add_custom_target(cil_libraries_${mode} ALL DEPENDS ${dir}/libs/bridge.sevm ${dir}/libs/triple.sevm)

  function(run_collected name source)
    sevm_cil_again(${name}_${mode} ${dir}/${name}.sevm ${name} OPTIONS ${options})
    add_test(NAME cil-${name}-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${source}
      -DPROGRAM=${dir}/${name}.sevm -DDIR=${dir}/run/${name} -P ${run})
  endfunction()
  foreach(name system imports)
    run_collected(${name} ${CMAKE_CURRENT_SOURCE_DIR}/${name}/Program.cs)
  endforeach()
  sevm_cil(sample_trees_${mode} ${dir}/sample_trees.sevm ${CMAKE_SOURCE_DIR}/samples/csharp/trees/trees.csproj OPTIONS ${options})
  add_test(NAME cil-sample_trees-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_SOURCE_DIR}/samples/csharp/trees/Program.cs -DPROGRAM=${dir}/sample_trees.sevm -DDIR=${dir}/run/sample_trees -P ${run})
  sevm_cil(collected_${mode} ${dir}/collected.sevm ${CMAKE_CURRENT_SOURCE_DIR}/collected/cil-collected.csproj OPTIONS ${options})
  add_test(NAME cil-collected-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/collected/Program.cs -DPROGRAM=${dir}/collected.sevm -DDIR=${dir}/run/collected -P ${run})
  sevm_cil(pointers_${mode} ${dir}/pointers.sevm ${CMAKE_CURRENT_SOURCE_DIR}/pointers/cil-pointers.csproj OPTIONS ${options})
  add_test(NAME cil-pointers-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/pointers/Program.cs -DPROGRAM=${dir}/pointers.sevm -DDIR=${dir}/run/pointers -P ${run})
  run_collected(threads ${CMAKE_CURRENT_SOURCE_DIR}/threads/Program.cs)
  run_collected(locks ${CMAKE_CURRENT_SOURCE_DIR}/locks/Program.cs)
  run_collected(tasks ${CMAKE_CURRENT_SOURCE_DIR}/tasks/Program.cs)
  run_collected(tls ${CMAKE_CURRENT_SOURCE_DIR}/tls/Program.cs)
  sevm_cil_again(locks_ignored_${mode} ${dir}/locks_ignored.sevm locks OPTIONS ${options} --lock-without-threads ignore)
  add_test(NAME cil-locks-emulated-${mode} COMMAND cil_test_locks ${dir}/locks.sevm ${dir}/locks_ignored.sevm ${dir}/tasks.sevm collected)
  sevm_cil(sample_palindromes_${mode} ${dir}/sample_palindromes.sevm
    ${CMAKE_SOURCE_DIR}/samples/csharp/palindromes/palindromes.csproj OPTIONS ${options})
  add_test(NAME cil-sample_palindromes-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_SOURCE_DIR}/samples/csharp/palindromes/Program.cs -DPROGRAM=${dir}/sample_palindromes.sevm
    -DDIR=${dir}/run/sample_palindromes -P ${run})
  sevm_cil(collected_threads_${mode} ${dir}/collected_threads.sevm
    ${CMAKE_CURRENT_SOURCE_DIR}/collected_threads/cil-collected_threads.csproj OPTIONS ${options})
  add_test(NAME cil-collected_threads-${mode} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/collected_threads/Program.cs -DPROGRAM=${dir}/collected_threads.sevm
    -DDIR=${dir}/run/collected_threads -P ${run})
  foreach(name IN LISTS samples)
    run_collected(sample_${name} ${CMAKE_SOURCE_DIR}/samples/csharp/${name}/Program.cs)
  endforeach()
  if(SEVM_URT_FFI)
    run_collected(ffi ${CMAKE_CURRENT_SOURCE_DIR}/ffi/Program.cs)
    set_property(TEST cil-ffi-${mode} PROPERTY ENVIRONMENT_MODIFICATION
      "DYLD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;LD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>")
  endif()

  foreach(config Release Debug)
    sevm_cil_again(differential_${config}_${mode} ${dir}/differential_${config}.sevm differential_${config} OPTIONS ${options})
    add_test(NAME cil-differential-${config}-${mode} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE}
      -DNET=${cil_differential_net_DLL} -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${dir}/differential_${config}.sevm
      -DDIR=${dir}/run/differential_${config} -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
    add_test(NAME cil-network-${config}-${mode} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE}
      -DNET=${cil_differential_net_DLL} -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${dir}/differential_${config}.sevm -DARGS=network
      -DDIR=${dir}/run/network_${config} -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
    add_test(NAME cil-secure-${config}-${mode} COMMAND ${CMAKE_COMMAND} ${secure} -DURT=$<TARGET_FILE:sevm-urt>
      -DSEVM=${dir}/differential_${config}.sevm "-DARGS=secure|@ports@|@ca@" -DDIR=${dir}/run/secure_${config}
      -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
  endforeach()

  sevm_cil_again(panics_${mode} ${dir}/panics.sevm panics OPTIONS ${options})
  foreach(case "index|IndexOutOfRangeException" "nullvirtual|null" "nullinterface|null" "cast|InvalidCastException" "missing|FileNotFoundException.*does-not-exist"
      "memory|OutOfMemoryException" "recursion|overflow" "again|OwnException: own 3" "thread|OwnException: own 4")
    string(REPLACE "|" ";" case "${case}")
    list(GET case 0 argument)
    list(GET case 1 message)
    add_test(NAME cil-panic-${argument}-${mode} COMMAND sevm-urt ${dir}/panics.sevm ${argument})
    set_tests_properties(cil-panic-${argument}-${mode} PROPERTIES PASS_REGULAR_EXPRESSION "${message}")
  endforeach()

  sevm_cil_again(hosted_${mode} ${dir}/hosted.sevm hosted OPTIONS ${options})
  add_test(NAME cil-hosted-${mode} COMMAND cil_test_hosted ${dir}/hosted.sevm collected)
endforeach()

# In steps, of which every allocation does a small one, so the program changes its objects during collections.
foreach(program collected|collected sample_trees|../../samples/csharp/trees threads|threads tasks|tasks collected_threads|collected_threads)
  string(REPLACE "|" ";" program ${program})
  list(GET program 0 name)
  list(GET program 1 source)
  add_test(NAME cil-${name}-gc-steps COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> "-DEXTRA=--gc-work$<SEMICOLON>5"
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/${source}/Program.cs -DPROGRAM=${out}/gc-stress/${name}.sevm
    -DDIR=${out}/run/steps_${name} -P ${run})
endforeach()
foreach(config Release Debug)
  add_test(NAME cil-differential-${config}-gc-steps COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE}
    -DNET=${cil_differential_net_DLL} -DURT=$<TARGET_FILE:sevm-urt> "-DEXTRA=--gc-work$<SEMICOLON>5"
    -DSEVM=${out}/gc-stress/differential_${config}.sevm -DDIR=${out}/run/steps_differential_${config}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
endforeach()

if(NOT SEVM_SCHEDULER)
  return()
endif()
# Programs with threads, on emulated ones. The code of each has been built above.
foreach(program threads|threads|threads gc/threads|threads-gc|threads gc/collected_threads|collected_threads-gc|collected_threads
    sample_primes|primes|SAMPLE/primes gc/sample_palindromes|palindromes-gc|SAMPLE/palindromes)
  string(REPLACE "|" ";" program ${program})
  list(GET program 0 file)
  list(GET program 1 name)
  list(GET program 2 source)
  string(REPLACE "SAMPLE" "../../samples/csharp" source ${source})
  add_test(NAME cil-emulated-${name} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DEXTRA=--emulate-threads
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/${source}/Program.cs -DPROGRAM=${out}/${file}.sevm
    $<$<STREQUAL:${name},collected_threads-gc>:-DMORE_ARGS=no-files> -DDIR=${out}/run/emulated_${name} -P ${run})
endforeach()
