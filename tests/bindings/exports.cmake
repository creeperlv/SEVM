# cmake -DLIBRARY= -DTOOL= -DWINDOWS= [-DLIST=] -P exports.cmake
# The shared library exports the functions in LIST, or exports.txt, and nothing else.
if(WINDOWS)
  execute_process(COMMAND ${TOOL} /dump /nologo /exports ${LIBRARY} OUTPUT_VARIABLE text COMMAND_ERROR_IS_FATAL ANY)
  # ordinal, hint, address, name
  string(REGEX MATCHALL "\n +[0-9]+ +[0-9A-F]+ +[0-9A-F]+ +[^ \r\n]+" lines "${text}")
elseif(CMAKE_HOST_APPLE)
  execute_process(COMMAND ${TOOL} -gU ${LIBRARY} OUTPUT_VARIABLE text COMMAND_ERROR_IS_FATAL ANY)
  string(REGEX MATCHALL "[0-9a-f]+ [A-Za-z] _[^\n]+" lines "${text}")
  list(TRANSFORM lines REPLACE " _" " ") # every C name starts with it
else()
  # Without local symbols, which the linker adds for ASan and nobody can use.
  execute_process(COMMAND ${TOOL} -D --defined-only --extern-only ${LIBRARY} OUTPUT_VARIABLE text COMMAND_ERROR_IS_FATAL ANY)
  string(REGEX MATCHALL "[0-9a-f]+ [A-Za-z] [^\n]+" lines "${text}")
endif()
list(TRANSFORM lines REPLACE ".* " "")
if(NOT LIST)
  set(LIST ${CMAKE_CURRENT_LIST_DIR}/exports.txt)
endif()
file(STRINGS ${LIST} wanted)
set(missing ${wanted})
list(REMOVE_ITEM missing ${lines})
list(REMOVE_ITEM lines ${wanted})
if(missing OR lines)
  message(FATAL_ERROR "not exported: ${missing}\nexported by mistake: ${lines}")
endif()
