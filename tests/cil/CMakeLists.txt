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
foreach(name system threads imports)
  run_program(${name} SOURCE ${CMAKE_CURRENT_SOURCE_DIR}/${name}/Program.cs PROJECT ${CMAKE_CURRENT_SOURCE_DIR}/${name}/cil-${name}.csproj)
endforeach()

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
foreach(config Release Debug)
  sevm_cil(differential_${config} ${out}/differential_${config}.sevm ${CMAKE_CURRENT_SOURCE_DIR}/differential/sevm/differential.csproj
    CONFIG ${config} SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/differential/source)
  add_test(NAME cil-differential-${config} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DNET=${cil_differential_net_DLL}
    -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${out}/differential_${config}.sevm -DDIR=${out}/run/differential_${config}
    -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
endforeach()

# The translation as a part of dotnet build.
add_test(NAME cil-msbuild COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DROOT=${CMAKE_SOURCE_DIR}
  -DURT=$<TARGET_FILE:sevm-urt> -DSEVMASM=${sevmasm_DLL} -DDIR=${out}/msbuild -P ${CMAKE_CURRENT_SOURCE_DIR}/msbuild.cmake)

# The same with the package Sevm.Sdk, in projects that know nothing of this repository.
add_test(NAME cil-sdk-package COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DROOT=${CMAKE_SOURCE_DIR}
  -DURT=$<TARGET_FILE:sevm-urt> -DDIR=${out}/sdk -P ${CMAKE_CURRENT_SOURCE_DIR}/sdk.cmake)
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
    "failfast|own message" "recursion|stack overflow")
  string(REPLACE "|" ";" case "${case}")
  list(GET case 0 argument)
  list(GET case 1 message)
  add_test(NAME cil-panic-${argument} COMMAND sevm-urt ${out}/panics.sevm ${argument})
  set_tests_properties(cil-panic-${argument} PROPERTIES PASS_REGULAR_EXPRESSION "${message}")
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
# Each test runs with the collector inside the VM, and as <name>-guest with that of sevmgc.sevm.
# Programs for the native collector run only with it, and without the module.
function(collected_test name)
  set(native ${ARGN})
  set(guest ${ARGN})
  list(TRANSFORM guest REPLACE "^(-DDIR=.*)$" "\\1-guest") # both may run at the same time
  list(FIND ARGN -P script)
  list(GET ARGN 0 command)
  if(script GREATER -1)
    list(INSERT guest ${script} -DEXTRA=--no-native-gc)
  elseif(command STREQUAL sevm-urt)
    list(INSERT guest 1 --no-native-gc)
  else()
    list(APPEND native native)
  endif()
  if(NOT modules)
    list(FILTER native EXCLUDE REGEX "^-DMODULES=")
  endif()
  add_test(NAME ${name} COMMAND ${native})
  if(modules)
    add_test(NAME ${name}-guest COMMAND ${guest})
    set(added ${name} ${name}-guest PARENT_SCOPE)
  else()
    set(added ${name} PARENT_SCOPE)
  endif()
endfunction()
foreach(mode gc gc-stress gc-native gc-native-stress)
  set(options --${mode})
  set(modules --lib-path ${SEVM_MODULES})
  if(mode MATCHES native)
    set(options --gc-native)
    set(modules "")
  endif()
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
    collected_test(cil-${name}-${mode} ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${source}
      -DPROGRAM=${dir}/${name}.sevm -DDIR=${dir}/run/${name} -DMODULES=${SEVM_MODULES} -P ${run})
    set(added ${added} PARENT_SCOPE)
  endfunction()
  foreach(name system imports)
    run_collected(${name} ${CMAKE_CURRENT_SOURCE_DIR}/${name}/Program.cs)
  endforeach()
  sevm_cil(sample_trees_${mode} ${dir}/sample_trees.sevm ${CMAKE_SOURCE_DIR}/samples/csharp/trees/trees.csproj OPTIONS ${options})
  collected_test(cil-sample_trees-${mode} ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_SOURCE_DIR}/samples/csharp/trees/Program.cs -DPROGRAM=${dir}/sample_trees.sevm -DDIR=${dir}/run/sample_trees
    -DMODULES=${SEVM_MODULES} -P ${run})
  sevm_cil(collected_${mode} ${dir}/collected.sevm ${CMAKE_CURRENT_SOURCE_DIR}/collected/cil-collected.csproj OPTIONS ${options})
  collected_test(cil-collected-${mode} ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/collected/Program.cs -DPROGRAM=${dir}/collected.sevm -DDIR=${dir}/run/collected
    -DMODULES=${SEVM_MODULES} -P ${run})
  if(mode MATCHES native)
    run_collected(threads ${CMAKE_CURRENT_SOURCE_DIR}/threads/Program.cs)
    sevm_cil(sample_palindromes_${mode} ${dir}/sample_palindromes.sevm
      ${CMAKE_SOURCE_DIR}/samples/csharp/palindromes/palindromes.csproj OPTIONS ${options})
    collected_test(cil-sample_palindromes-${mode} ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
      -DSOURCE=${CMAKE_SOURCE_DIR}/samples/csharp/palindromes/Program.cs -DPROGRAM=${dir}/sample_palindromes.sevm
      -DDIR=${dir}/run/sample_palindromes -P ${run})
    sevm_cil(collected_threads_${mode} ${dir}/collected_threads.sevm
      ${CMAKE_CURRENT_SOURCE_DIR}/collected_threads/cil-collected_threads.csproj OPTIONS ${options})
    collected_test(cil-collected_threads-${mode} ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt>
      -DSOURCE=${CMAKE_CURRENT_SOURCE_DIR}/collected_threads/Program.cs -DPROGRAM=${dir}/collected_threads.sevm
      -DDIR=${dir}/run/collected_threads -P ${run})
  endif()
  set(collected_samples ${samples})
  if(NOT mode MATCHES native)
    list(REMOVE_ITEM collected_samples primes) # has threads
  endif()
  foreach(name IN LISTS collected_samples)
    run_collected(sample_${name} ${CMAKE_SOURCE_DIR}/samples/csharp/${name}/Program.cs)
  endforeach()
  if(SEVM_URT_FFI)
    run_collected(ffi ${CMAKE_CURRENT_SOURCE_DIR}/ffi/Program.cs)
    set_property(TEST ${added} PROPERTY ENVIRONMENT_MODIFICATION
      "DYLD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;LD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>;PATH=path_list_prepend:$<TARGET_FILE_DIR:urt_testlib>")
  endif()

  foreach(config Release Debug)
    sevm_cil_again(differential_${config}_${mode} ${dir}/differential_${config}.sevm differential_${config} OPTIONS ${options})
    collected_test(cil-differential-${config}-${mode} ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE}
      -DNET=${cil_differential_net_DLL} -DURT=$<TARGET_FILE:sevm-urt> -DSEVM=${dir}/differential_${config}.sevm
      -DDIR=${dir}/run/differential_${config} -DMODULES=${SEVM_MODULES} -P ${CMAKE_CURRENT_SOURCE_DIR}/diff.cmake)
  endforeach()

  sevm_cil_again(panics_${mode} ${dir}/panics.sevm panics OPTIONS ${options})
  foreach(case "index|IndexOutOfRangeException" "nullvirtual|null" "missing|FileNotFoundException.*does-not-exist"
      "memory|OutOfMemoryException" "recursion|overflow")
    string(REPLACE "|" ";" case "${case}")
    list(GET case 0 argument)
    list(GET case 1 message)
    collected_test(cil-panic-${argument}-${mode} sevm-urt ${modules} ${dir}/panics.sevm ${argument})
    set_tests_properties(${added} PROPERTIES PASS_REGULAR_EXPRESSION "${message}")
  endforeach()

  sevm_cil_again(hosted_${mode} ${dir}/hosted.sevm hosted OPTIONS ${options})
  collected_test(cil-hosted-${mode} cil_test_hosted ${dir}/hosted.sevm ${SEVM_MODULES}/sevmgc.sevm)
endforeach()
add_test(NAME cil-gc-native-refused COMMAND sevm-urt --no-native-gc ${out}/gc-native/sample_hello.sevm)
set_tests_properties(cil-gc-native-refused PROPERTIES PASS_REGULAR_EXPRESSION "NotSupportedException.*needs a host with the garbage collector")
