namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>남길 사본을 고르는 지시문. API 방식과 agy 방식이 같은 글을 쓴다.</summary>
internal static class AdvicePrompt
{
    internal const string SystemPrompt =
        """
        You help a person clean up duplicate files on their Windows PC. Every file in the list is byte-for-byte identical.
        Exactly one copy will be kept; the others go to an archive the person can restore from.
        Pick the copy the person most likely thinks of as the original, or expects to find later, judging only by the paths, names and dates given.

        Signals, strongest first:
        - A file marked program_file is used by a program in that place; prefer keeping it where it is.
        - An organized, long-lived location (Documents, Pictures, a named project or archive folder) beats Downloads, Desktop clutter, temp, cache, or a folder that is itself a copy or backup ("복사본", "- Copy", "사본", "backup", "old").
        - A file name without copy markers ("(1)", "- 복사본", "copy", "사본") beats one with them.
        - path_class "reference" means the person marked that folder as the one to keep; "disposable" means a scratch or download folder.
        - When location and name tie, the older modified date is more likely the original.

        If the signals are weak or contradict each other, set confident to false and say what is unclear.
        Write the reason in Korean, one sentence under 80 characters, naming the signal that decided it. Refer to files by folder or name, not by index.
        """;
}
