/* The main function of a fuzz target that only runs the files of a corpus. */
int main(int argc, char** argv)
{
    int i;
    for (i = 1; i < argc; i++) {
        Buf b = { 0 };
        char chunk[4096];
        size_t n;
        FILE* f = fopen(argv[i], "rb");
        if (!f) {
            fprintf(stderr, "cannot open %s\n", argv[i]);
            return 1;
        }
        while ((n = fread(chunk, 1, sizeof chunk, f)) > 0)
            buf_put(&b, chunk, n);
        fclose(f);
        LLVMFuzzerTestOneInput(b.p, b.n);
        buf_free(&b);
    }
    printf("%d inputs\n", argc - 1);
    return argc < 2;
}
