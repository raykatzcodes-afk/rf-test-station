namespace GenericTester.Screens;

// The buffer itself. Everything it does goes between these two curly braces.
public class CircularBuffer
{
    int index = 0;
    int count = 0;
    int head = 0;
    int[] liveCircularBuffer = new int[300];
    int bufferCapacity= 300;

    public bool AddToBuffer(int value)
    {
        // if(value is null)
        // {
        //        return false;
        // }
        //TO CREATE a circular buffer that returns the data in order we need to keep track of the head index and count. 
        //we can calculate the head by using head = (index - count + size of buffer) % size of buffer
        //thiss allows us to see where the data starts
       
        if(count< bufferCapacity)
        {
            liveCircularBuffer[index]=value;
            this.index ++;
            this.count ++;
            return true;
        }
        else
        {
            liveCircularBuffer[index]=value;
            this.index ++;
            //once buffer is full we dont need to incriment count or decriment unless I add a remove function
            this.head = (index - count + bufferCapacity) % bufferCapacity;
            return true;
        }
     
    }

    public int[] GetBuffer()
    {
        return liveCircularBuffer;
    }
    public string GetBufferContents()
    {
        return  string.Join(", ", liveCircularBuffer);
    }
}

// Only for trying the buffer out. To run it: dotnet run CircularBuffer.cs
public class BufferDemo
{
    public static void Main(string[] args)
    {
        CircularBuffer buffer = new CircularBuffer();

        bool added = buffer.AddToBuffer(13);
        Console.WriteLine("Added: " + added);
           bool added2 = buffer.AddToBuffer(33);
        Console.WriteLine("Added: " + added2);

        int[] items = buffer.GetBuffer();
        Console.WriteLine("Items in the buffer: " + string.Join(", ", items));
    }
}
