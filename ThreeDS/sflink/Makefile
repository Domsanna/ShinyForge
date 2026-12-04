# ShinyForge Link sysmodule. Build with tools/build-3ds.sh (WSL, devkitARM + libctru + makerom).
ifeq ($(strip $(DEVKITARM)),)
$(error "Please set DEVKITARM in your environment. export DEVKITARM=<path to>devkitARM")
endif
include $(DEVKITARM)/base_rules

TARGET   := sflink
# Luma's pm only launches 0004013x sysmodules whose id ends in 02 (makerom makes ...01; see set_title_id.py)
TITLE_ID := 000401300F5F0102
BUILD    := build
CTRULIB  ?= $(DEVKITPRO)/libctru
ARCH     := -march=armv6k -mtune=mpcore -mfloat-abi=hard -mtp=soft
CFLAGS   := -std=gnu11 -Wall -Wextra -Werror -Wno-unused-parameter -Os -mword-relocations -ffunction-sections \
            -fdata-sections $(ARCH) -D__3DS__ -I$(CTRULIB)/include -Isource
ASFLAGS  := $(ARCH)
LDFLAGS  := -specs=3dsx.specs $(ARCH) -Wl,--gc-sections,-Map,$(BUILD)/$(TARGET).map
LIBS     := -L$(CTRULIB)/lib -lctru -lm

OBJS := $(BUILD)/main.o $(BUILD)/csvc.o

# Shipped as a .cxi that Luma loads from /luma/sysmodules/<title id>.cxi. (An installed CIA crashed Luma's loader on
# real hardware: Process9 answered E0C046F8 "not supported" when the loader read .code from the installed title.)
all: $(TARGET).cxi

$(BUILD):
	@mkdir -p $@

$(BUILD)/%.o: source/%.c source/csvc.h | $(BUILD)
	$(CC) $(CFLAGS) -c $< -o $@

$(BUILD)/%.o: source/%.s | $(BUILD)
	$(CC) -x assembler-with-cpp $(ASFLAGS) -c $< -o $@

$(TARGET).elf: $(OBJS)
	$(CC) $(LDFLAGS) $(OBJS) $(LIBS) -o $@

$(TARGET).cxi: $(TARGET).elf $(TARGET).rsf
	makerom -f ncch -rsf $(TARGET).rsf -o $@ -elf $<
	python3 set_title_id.py $@ $(TITLE_ID)

clean:
	rm -rf $(BUILD) $(TARGET).elf $(TARGET).cxi $(TARGET).cia

.PHONY: all clean
