
#ifndef THERMI_FRAMES_H
#define THERMI_FRAMES_H

// Decides once, as the first instance is made, whether this process is counted.
void frames_start(void);

// Counts one present, sending the batch when it is due; never waits.
void frames_count(void);

void frames_flush(void);

#endif
