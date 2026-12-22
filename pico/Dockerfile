# The emulated Pico W: the firmware's protocol code with in-memory pins, on TCP 5555.
FROM python:3.13-alpine
WORKDIR /pico
COPY fixture.py emulator.py ./
RUN adduser -D pico
USER pico
EXPOSE 5555
CMD ["python", "-u", "emulator.py", "5555"]
